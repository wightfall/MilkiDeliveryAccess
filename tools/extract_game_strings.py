#!/usr/bin/env python3
"""
Extract and categorize all English text strings from Milki Delivery Demo's
Unity data bundle (data.unity3d) and decompiled C# source files.

Produces a deduplicated, categorized JSON file (and optionally a canonical
plain-text .txt locale template) suitable for localization auditing and
accessibility mod translation dictionaries.

Usage:
    python extract_game_strings.py \
        --data "C:\\Program Files (x86)\\Steam\\steamapps\\common\\Milki Delivery Demo\\MilkiDelivery_Data\\data.unity3d" \
        --source "C:\\Users\\User\\MDAccess-work\\decompiled-source" \
        --out "C:\\Users\\User\\MDAccess-work\\docs\\extracted-game-strings.json" \
        --out-txt "C:\\Users\\User\\MDAccess-work\\MilkiDeliveryAccess\\locales\\game_en_template.txt"
"""

from __future__ import annotations

import argparse
import json
import os
import re
import struct
from collections import OrderedDict
from pathlib import Path
from typing import Any

import UnityPy


class BinReader:
    """Little-endian binary reader matching Unity's MonoBehaviour serializer."""

    def __init__(self, data: bytes, offset: int = 0) -> None:
        self.data = data
        self.pos = offset

    def remaining(self) -> int:
        return len(self.data) - self.pos

    def align4(self) -> None:
        rem = self.pos & 3
        if rem:
            self.pos += 4 - rem

    def read_i32(self) -> int:
        val = struct.unpack_from("<i", self.data, self.pos)[0]
        self.pos += 4
        return val

    def read_u32(self) -> int:
        val = struct.unpack_from("<I", self.data, self.pos)[0]
        self.pos += 4
        return val

    def read_i64(self) -> int:
        val = struct.unpack_from("<q", self.data, self.pos)[0]
        self.pos += 8
        return val

    def read_f32(self) -> float:
        val = struct.unpack_from("<f", self.data, self.pos)[0]
        self.pos += 4
        return val

    def read_bool_aligned(self) -> bool:
        val = self.data[self.pos] != 0
        self.pos += 1
        self.align4()
        return val

    def read_pptr(self) -> tuple[int, int]:
        fid = self.read_i32()
        pid = self.read_i64()
        return fid, pid

    def read_string(self) -> str:
        length = self.read_i32()
        if length < 0 or self.pos + length > len(self.data):
            raise ValueError(f"Invalid string length {length} at offset {self.pos - 4}")
        raw = self.data[self.pos : self.pos + length]
        self.pos += length
        self.align4()
        return raw.decode("utf-8", errors="replace")

    def read_vec2(self) -> tuple[float, float]:
        return (self.read_f32(), self.read_f32())

    def read_vec4(self) -> tuple[float, float, float, float]:
        return (self.read_f32(), self.read_f32(), self.read_f32(), self.read_f32())

    def read_color(self) -> tuple[float, float, float, float]:
        return self.read_vec4()


# ---- Unity struct readers matching Assembly-CSharp exact field layouts ----

def read_resource_change_effect(r: BinReader) -> dict[str, int]:
    return {
        "Type": r.read_i32(),
        "ItemId": r.read_i32(),
        "Amount": r.read_i32(),
    }


def read_interaction_choice(r: BinReader) -> dict[str, Any]:
    content_text = r.read_string()
    cost_count = r.read_i32()
    costs = [read_resource_change_effect(r) for _ in range(cost_count)]
    gain_count = r.read_i32()
    gains = [read_resource_change_effect(r) for _ in range(gain_count)]
    return {"ContentText": content_text, "CostEffects": costs, "GainEffects": gains}


def read_interaction_info(r: BinReader) -> dict[str, Any]:
    itype = r.read_i32()
    dialogue_line = r.read_string()
    main_choice = read_interaction_choice(r)
    return {
        "InteractionType": itype,
        "DialogueLine": dialogue_line,
        "MainChoice": main_choice,
    }


def read_dialogue_line(r: BinReader) -> dict[str, str]:
    name = r.read_string()
    dialogue = r.read_string()
    return {"Name": name, "Dialogue": dialogue}


def read_dialogue_info(r: BinReader) -> dict[str, Any]:
    dialogue_id = r.read_string()
    count = r.read_i32()
    lines = [read_dialogue_line(r) for _ in range(count)]
    return {"DialogueId": dialogue_id, "Lines": lines}


def read_quest_reward_info(r: BinReader) -> dict[str, Any]:
    count = r.read_i32()
    changes = [read_resource_change_effect(r) for _ in range(count)]
    extra = r.read_string()
    return {"ResourceChanges": changes, "ExtraInfo": extra}


# ---- Helper to clean and filter strings ----

PLACEHOLDER_STRINGS = {
    "",
    "FILL_ME",
    "FILL ME",
    "<MISSING TEXT>",
    "New Text",
    "Option A",
    "Option B",
    "Option C",
    "n",
}


def normalize_text(s: str) -> str:
    return s.replace("\r\n", "\n").strip()


def is_meaningful_text(s: str) -> bool:
    s = normalize_text(s)
    if not s or s in PLACEHOLDER_STRINGS:
        return False
    # Ignore pure numeric/symbol placeholders like "0", "99", "00:00", "+1", "1 / 1", "x2"
    if re.fullmatch(r"[\d\s\+\-\./:,%xX!?()]+", s):
        return False
    # Require at least one alphabetic character
    if not any(ch.isalpha() for ch in s):
        return False
    return True


def add_unique(bucket: OrderedDict[str, list[str]], text: str, source: str) -> None:
    norm = normalize_text(text)
    if not is_meaningful_text(norm):
        return
    sources = bucket.setdefault(norm, [])
    if source not in sources:
        sources.append(source)


# ---- Parsing TMPro.TextMeshProUGUI and UnityEngine.UI.Text ----

def parse_tmp_text(body: bytes) -> str | None:
    """
    TMPro.TextMeshProUGUI inherits MaskableGraphic -> Graphic -> UIBehaviour.
    Layout before m_text:
      m_Material: PPtr (12)
      m_Color: Color (16)
      m_RaycastTarget: bool (1)
      m_RaycastPadding: Vector4 (16) -- wait, bool aligned to 4 -> 4
      m_Maskable: bool (1 -> 4)
      m_OnCullStateChanged: PersistentCallGroup (int32 count + calls)
      m_text: string
    Because PersistentCallGroup can have variable size if listeners exist,
    we parse Graphic + PersistentCallGroup accurately.
    """
    try:
        r = BinReader(body)
        r.read_pptr()  # m_Material
        r.read_color()  # m_Color
        r.read_bool_aligned()  # m_RaycastTarget
        r.read_vec4()  # m_RaycastPadding
        r.read_bool_aligned()  # m_Maskable
        # UnityEventBase m_OnCullStateChanged -> m_PersistentCalls.m_Calls (array)
        call_count = r.read_i32()
        if call_count != 0:
            # Rare; fallback scan if calls exist
            return None
        # TMP_Text.m_text
        return r.read_string()
    except Exception:
        return None


def parse_ugui_text(body: bytes) -> str | None:
    """
    UnityEngine.UI.Text inherits MaskableGraphic -> Graphic.
    After m_OnCullStateChanged (0 calls):
      m_FontData:
        m_Font: PPtr (12)
        m_FontSize: int (4)
        m_FontStyle: int (4)
        m_BestFit: bool (4 aligned)
        m_MinSize: int (4)
        m_MaxSize: int (4)
        m_Alignment: int (4)
        m_AlignByGeometry: bool (4 aligned)
        m_RichText: bool (4 aligned)
        m_HorizontalOverflow: int (4)
        m_VerticalOverflow: int (4)
        m_LineSpacing: float (4)
      m_Text: string
    """
    try:
        r = BinReader(body)
        r.read_pptr()  # m_Material
        r.read_color()  # m_Color
        r.read_bool_aligned()  # m_RaycastTarget
        r.read_vec4()  # m_RaycastPadding
        r.read_bool_aligned()  # m_Maskable
        call_count = r.read_i32()
        if call_count != 0:
            return None
        # FontData
        r.read_pptr()  # m_Font
        r.read_i32()  # m_FontSize
        r.read_i32()  # m_FontStyle
        r.read_bool_aligned()  # m_BestFit
        r.read_i32()  # m_MinSize
        r.read_i32()  # m_MaxSize
        r.read_i32()  # m_Alignment
        r.read_bool_aligned()  # m_AlignByGeometry
        r.read_bool_aligned()  # m_RichText
        r.read_i32()  # m_HorizontalOverflow
        r.read_i32()  # m_VerticalOverflow
        r.read_f32()  # m_LineSpacing
        return r.read_string()
    except Exception:
        return None


# ---- Code literal scanner for decompiled C# source ----

# Files that are known to contain user-facing hardcoded English strings
CODE_LITERAL_PATTERNS: list[tuple[str, str]] = [
    ("SettingsUI.cs", r'"(Last save:\s*)"'),
    ("TextFormattingHelper.cs", r'"(\{0\} (?:minute|second)\{1\} ago\.)"'),
    ("MapDescriptionPanel.cs", r'"(Undiscovered|Someone is there|Deliver <color=#04768D><size=30>\{deliveryInfo\.MilkCount\}</size></color> fresh milk|\s*ROAD)"'),
    ("MapTireRequiredDisplay.cs", r'"(Basic Tires)"'),
    ("InventoryPanelUpgrades.cs", r'"(Dirt|Basic)"'),
    ("ItemDescriptionPanel.cs", r'"(Select an item to learn more about it\.)"'),
    ("UpgradeDescriptionPanel.cs", r'"(Select an upgrade to learn more about it\.)"'),
    ("ShopDialogues.cs", r'(?:Dialogue|Name)\s*=\s*(?:\(\(Random\.value < 0\.5f\) \? )?"([^"\n]+)"(?:\s*:\s*"([^"\n]+)")?'),
    ("HUDResourcesDisplay.cs", r'\$"(DAY\s+\{PlayerData\.Day\})"'),
    ("NightPanel.cs", r'\$"(DAY \{PlayerData\.Day\})"'),
    ("PlayerData.cs", r'return "(am|pm)";'),
    ("DialogueUI.cs", r'const string (?:NEHA|MILKI)_NAME = "([^"]+)";'),
    ("FarmCowManager.cs", r'\$"(\+\{num\}%)"'),
]


def extract_code_literals(
    source_dir: Path,
    bucket: OrderedDict[str, list[str]],
    dialogues_bucket: OrderedDict[str, list[str]] | None = None,
) -> None:
    """Scan decompiled C# source files for user-facing hardcoded English strings."""
    if not source_dir.exists():
        return

    # 1. Explicit curated patterns (captures interpolated templates & exact UI phrases)
    for fname, pattern in CODE_LITERAL_PATTERNS:
        fpath = source_dir / fname
        if not fpath.exists():
            continue
        content = fpath.read_text(encoding="utf-8", errors="replace")
        for m in re.finditer(pattern, content):
            for grp in m.groups():
                if grp:
                    add_unique(bucket, grp, f"code:{fname}")
                    if fname == "ShopDialogues.cs" and dialogues_bucket is not None:
                        add_unique(dialogues_bucket, grp, f"ShopDialogues:{fname}")

    # 2. Broad scan across ALL .cs files for any `.text = "..."` or `.text = $"..."` assignments
    text_assign_re = re.compile(r'\.text\s*=\s*(?:\$?"([^"\n]+)")')
    for fpath in sorted(source_dir.glob("*.cs")):
        content = fpath.read_text(encoding="utf-8", errors="replace")
        for m in text_assign_re.finditer(content):
            val = m.group(1)
            # Exclude pure interpolation placeholders like "{money}" or "{_locationId}"
            stripped = re.sub(r"\{[^}]+\}", "", val).strip()
            if any(ch.isalpha() for ch in stripped) and stripped not in ("m", "x", "/"):
                add_unique(bucket, val, f"code:{fpath.name}")


# ---- Main extraction pipeline ----

SCENE_MAP = {
    "level0": "Menu - Main",
    "level1": "Game - Intro",
    "level2": "Game - Main",
    "sharedassets0.assets": "sharedassets0 (Menu - Main)",
    "sharedassets1.assets": "sharedassets1 (Game - Intro)",
    "sharedassets2.assets": "sharedassets2 (Game - Main)",
    "resources.assets": "resources.assets",
    "globalgamemanagers.assets": "globalgamemanagers.assets",
}


def extract_from_unity3d(data_path: Path, source_dir: Path) -> dict[str, Any]:
    env = UnityPy.load(str(data_path))

    # Build MonoScript lookup: (assets_file, path_id) -> full class name
    scripts: dict[tuple[Any, int], str] = {}
    for obj in env.objects:
        if obj.type.name == "MonoScript":
            d = obj.read()
            cls = f"{d.m_Namespace}.{d.m_ClassName}" if d.m_Namespace else d.m_ClassName
            scripts[(obj.assets_file, obj.path_id)] = cls

    def resolve_mb(obj: Any) -> tuple[str, str, int, bytes]:
        raw = obj.get_raw_data()
        go_fid, go_pid = struct.unpack_from("<iq", raw, 0)
        sc_fid, sc_pid = struct.unpack_from("<iq", raw, 16)
        name_len = struct.unpack_from("<i", raw, 28)[0]
        if 0 <= name_len < 512 and 32 + name_len <= len(raw):
            name = raw[32 : 32 + name_len].decode("utf-8", errors="replace")
            aligned_end = 32 + ((name_len + 3) & ~3)
        else:
            name = ""
            aligned_end = 32

        af = obj.assets_file
        if sc_fid == 0:
            target_af = af
        else:
            ext = af.externals[sc_fid - 1]
            target_af = None
            for k, v in env.cabs.items():
                if k.lower() == ext.path.lower() or ext.path.lower().endswith(k.lower()):
                    target_af = v
                    break
        cls = scripts.get((target_af, sc_pid), f"Unknown({sc_pid})")
        return cls, name, go_pid, raw[aligned_end:]

    def get_go_name(obj: Any, go_pid: int) -> str:
        if go_pid and go_pid in obj.assets_file.objects:
            try:
                return obj.assets_file.objects[go_pid].read().m_Name
            except Exception:
                return ""
        return ""

    categories: dict[str, OrderedDict[str, list[str]]] = {
        "ui_labels": OrderedDict(),
        "tooltips": OrderedDict(),
        "characters": OrderedDict(),
        "locations": OrderedDict(),
        "items": OrderedDict(),
        "upgrades": OrderedDict(),
        "interactables": OrderedDict(),
        "quests": OrderedDict(),
        "dialogues": OrderedDict(),
        "code_literals": OrderedDict(),
    }

    parse_stats: dict[str, int] = {}

    def record_dialogue_info(dinfo: dict[str, Any], src: str) -> None:
        did = dinfo.get("DialogueId", "")
        tag = f"{src}:{did}" if did else src
        for line in dinfo.get("Lines", []):
            if line.get("Name"):
                add_unique(categories["dialogues"], line["Name"], f"{tag}:speaker")
            if line.get("Dialogue"):
                add_unique(categories["dialogues"], line["Dialogue"], tag)

    def record_interaction_info(iinfo: dict[str, Any], bucket_key: str, src: str) -> None:
        if iinfo.get("DialogueLine"):
            add_unique(categories[bucket_key], iinfo["DialogueLine"], f"{src}:prompt")
        mc = iinfo.get("MainChoice", {})
        if mc.get("ContentText"):
            add_unique(categories[bucket_key], mc["ContentText"], f"{src}:choice")

    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        cls, asset_name, go_pid, body = resolve_mb(obj)
        af_name = SCENE_MAP.get(obj.assets_file.name, obj.assets_file.name)

        try:
            if cls == "TMPro.TextMeshProUGUI":
                txt = parse_tmp_text(body)
                if txt is not None:
                    go_name = get_go_name(obj, go_pid)
                    add_unique(categories["ui_labels"], txt, f"{af_name}:TMP:{go_name}")
                    parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "UnityEngine.UI.Text":
                # Skip Unity URP's built-in DebugUI prefabs in resources.assets
                if obj.assets_file.name == "resources.assets":
                    continue
                txt = parse_ugui_text(body)
                if txt is not None:
                    go_name = get_go_name(obj, go_pid)
                    add_unique(categories["ui_labels"], txt, f"{af_name}:Text:{go_name}")
                    parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "TooltipOnHover":
                r = BinReader(body)
                default_text = r.read_string()
                go_name = get_go_name(obj, go_pid)
                add_unique(categories["tooltips"], default_text, f"{af_name}:TooltipOnHover:{go_name}")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "CharacterDataObject":
                r = BinReader(body)
                _cid = r.read_i32()
                display_name = r.read_string()
                _portrait = r.read_pptr()
                d_count = r.read_i32()
                dialogues = [read_dialogue_info(r) for _ in range(d_count)]
                add_unique(categories["characters"], display_name, f"CharacterDataObject:{asset_name}")
                for dinfo in dialogues:
                    record_dialogue_info(dinfo, f"Character:{asset_name}")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "LocationDataObject":
                r = BinReader(body)
                _lid = r.read_i32()
                display_name = r.read_string()
                add_unique(categories["locations"], display_name, f"LocationDataObject:{asset_name}")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "InventoryItemDataObject":
                r = BinReader(body)
                _iid = r.read_i32()
                _icon = r.read_pptr()
                display_name = r.read_string()
                desc_flavor = r.read_string()
                desc_effect = r.read_string()
                tag_count = r.read_i32()
                tags = [r.read_string() for _ in range(tag_count)]
                _cost = r.read_i32()
                _can_use = r.read_bool_aligned()
                _effect = read_resource_change_effect(r)
                _can_discard = r.read_bool_aligned()
                _is_cow_food = r.read_bool_aligned()
                desc_food = r.read_string()
                src = f"InventoryItemDataObject:{asset_name}"
                add_unique(categories["items"], display_name, f"{src}:name")
                add_unique(categories["items"], desc_flavor, f"{src}:flavor")
                add_unique(categories["items"], desc_effect, f"{src}:effect")
                for t in tags:
                    add_unique(categories["items"], t, f"{src}:tag")
                add_unique(categories["items"], desc_food, f"{src}:food_desc")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "UpgradeDataObject":
                r = BinReader(body)
                _uid = r.read_i32()
                _max_lvl = r.read_i32()
                _icon = r.read_pptr()
                display_name = r.read_string()
                desc_flavor = r.read_string()
                desc_effect = r.read_string()
                src = f"UpgradeDataObject:{asset_name}"
                add_unique(categories["upgrades"], display_name, f"{src}:name")
                add_unique(categories["upgrades"], desc_flavor, f"{src}:flavor")
                add_unique(categories["upgrades"], desc_effect, f"{src}:effect")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "InteractableDataObject":
                r = BinReader(body)
                iinfo = read_interaction_info(r)
                record_interaction_info(iinfo, "interactables", f"InteractableDataObject:{asset_name}")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "RoadInteractableDataObject":
                r = BinReader(body)
                iinfo = read_interaction_info(r)
                intro = read_dialogue_info(r)
                outro = read_dialogue_info(r)
                record_interaction_info(iinfo, "interactables", f"RoadInteractableDataObject:{asset_name}")
                record_dialogue_info(intro, f"RoadInteractable:{asset_name}:intro")
                record_dialogue_info(outro, f"RoadInteractable:{asset_name}:outro")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "VendingMachine":
                r = BinReader(body)
                iinfo = read_interaction_info(r)
                record_interaction_info(iinfo, "interactables", f"{af_name}:VendingMachine")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "RoadDog":
                r = BinReader(body)
                iinfo = read_interaction_info(r)
                record_interaction_info(iinfo, "interactables", f"{af_name}:RoadDog:redo")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "InteractionsParams":
                r = BinReader(body)
                cancel_choice = read_interaction_choice(r)
                delivery_info = read_interaction_info(r)
                confirm_travel = read_interaction_info(r)
                if cancel_choice.get("ContentText"):
                    add_unique(categories["interactables"], cancel_choice["ContentText"], "InteractionsParams:DefaultCancel")
                record_interaction_info(delivery_info, "interactables", "InteractionsParams:DefaultDelivery")
                record_interaction_info(confirm_travel, "interactables", "InteractionsParams:ConfirmTravel")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "BikeDialogues":
                r = BinReader(body)
                count = r.read_i32()
                for _ in range(count):
                    neha_id = r.read_i32()
                    dinfo = read_dialogue_info(r)
                    record_dialogue_info(dinfo, f"BikeDialogues:{neha_id}")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "IntroManager":
                r = BinReader(body)
                _music = r.read_i32()
                _t_before = r.read_f32()
                _t_after = r.read_f32()
                _pos = r.read_vec2()
                dinfo = read_dialogue_info(r)
                record_dialogue_info(dinfo, "IntroManager")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "TutoDialogue":
                r = BinReader(body)
                line = read_dialogue_line(r)
                go_name = get_go_name(obj, go_pid)
                if line.get("Name"):
                    add_unique(categories["dialogues"], line["Name"], f"{af_name}:TutoDialogue:{go_name}:speaker")
                if line.get("Dialogue"):
                    add_unique(categories["dialogues"], line["Dialogue"], f"{af_name}:TutoDialogue:{go_name}")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "TripParams":
                r = BinReader(body)
                # 6 floats, 1 int, 2 floats, 3 ints, 1 float, 1 int, 2 floats
                for _ in range(6):
                    r.read_f32()
                r.read_i32()
                r.read_f32()
                r.read_f32()
                for _ in range(3):
                    r.read_i32()
                r.read_f32()
                r.read_i32()
                r.read_f32()
                r.read_f32()
                rt_count = r.read_i32()
                for _ in range(rt_count):
                    _rtype = r.read_i32()
                    dname = r.read_string()
                    _icon = r.read_pptr()
                    _req_upg = r.read_i32()
                    _req_spr = r.read_pptr()
                    add_unique(categories["locations"], dname, f"TripParams:RoadType:{_rtype}")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls == "UIParams":
                r = BinReader(body)
                r.read_i32()  # _dialogueSoundFrequency
                r.read_f32()  # _dialogueTextSpeed
                r.read_i32()  # _dialogueMaxBubblesCount
                for _ in range(5):
                    r.read_color()
                for _ in range(9):
                    r.read_pptr()
                u_count = r.read_i32()
                for _ in range(u_count):
                    _uid = r.read_i32()
                    uname = r.read_string()
                    _uicon = r.read_pptr()
                    add_unique(categories["locations"], uname, f"UIParams:Utility:{_uid}")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

            elif cls.startswith("QUEST_"):
                r = BinReader(body)
                _qid = r.read_i32()
                _char_id = r.read_i32()
                qname = r.read_string()
                qdesc = r.read_string()
                obj_count = r.read_i32()
                objectives = [r.read_string() for _ in range(obj_count)]
                rewards = read_quest_reward_info(r)
                add_unique(categories["quests"], qname, f"{cls}:name")
                add_unique(categories["quests"], qdesc, f"{cls}:description")
                for idx, otxt in enumerate(objectives):
                    add_unique(categories["quests"], otxt, f"{cls}:objective_{idx}")
                if rewards.get("ExtraInfo"):
                    add_unique(categories["quests"], rewards["ExtraInfo"], f"{cls}:reward_extra")
                # Special case: QUEST_YOYO_BRIDGE_FOREST has serialized _giveItemsInfo after _itemsCount
                if cls == "QUEST_YOYO_BRIDGE_FOREST" and r.remaining() > 8:
                    _items_count = r.read_i32()
                    give_info = read_interaction_info(r)
                    record_interaction_info(give_info, "interactables", f"{cls}:giveItems")
                parse_stats[cls] = parse_stats.get(cls, 0) + 1

        except Exception as exc:
            print(f"[WARN] Failed parsing {cls} ({asset_name}) in {af_name}: {exc}")

    # Extract hardcoded C# UI literals (and ShopDialogues lines)
    extract_code_literals(source_dir, categories["code_literals"], categories["dialogues"])

    # Build final JSON structure
    counts = {cat: len(entries) for cat, entries in categories.items()}
    all_unique = set()
    for entries in categories.values():
        all_unique.update(entries.keys())

    output = {
        "metadata": {
            "game": "Milki Delivery Demo",
            "build_version": "Demo 1.0.5",
            "source_bundle": str(data_path),
            "source_decompiled": str(source_dir),
            "category_counts": counts,
            "total_category_entries": sum(counts.values()),
            "total_unique_strings_across_all_categories": len(all_unique),
            "parsed_component_counts": dict(sorted(parse_stats.items())),
        },
        "categories": {
            cat: [
                {"text": text, "sources": sources}
                for text, sources in entries.items()
            ]
            for cat, entries in categories.items()
        },
    }
    return output


def escape_locale_txt(text: str) -> str:
    """
    Escape a key or value for the canonical plain-text .txt locale format:
      \\\\ -> \\, \\n -> LF, \\r -> CR, \\t -> TAB, \\= -> =, \\# -> #,
      and \\s for leading/trailing ASCII spaces so real spaces survive trimming.
    """
    if not text:
        return ""

    # Determine leading and trailing space spans before escaping
    lead = 0
    while lead < len(text) and text[lead] == " ":
        lead += 1
    trail = 0
    if lead < len(text):
        while trail < len(text) - lead and text[len(text) - 1 - trail] == " ":
            trail += 1

    out: list[str] = []
    end_mid = len(text) - trail
    for idx, ch in enumerate(text):
        if idx < lead or idx >= end_mid:
            out.append(r"\s")
        elif ch == "\\":
            out.append(r"\\")
        elif ch == "\n":
            out.append(r"\n")
        elif ch == "\r":
            out.append(r"\r")
        elif ch == "\t":
            out.append(r"\t")
        elif ch == "=":
            out.append(r"\=")
        elif ch == "#":
            out.append(r"\#")
        else:
            out.append(ch)
    return "".join(out)


def unescape_locale_txt(text: str) -> str:
    """Inverse of escape_locale_txt for roundtrip verification and parsing."""
    out: list[str] = []
    i = 0
    n = len(text)
    while i < n:
        ch = text[i]
        if ch == "\\" and i + 1 < n:
            nxt = text[i + 1]
            if nxt == "\\":
                out.append("\\")
            elif nxt == "n":
                out.append("\n")
            elif nxt == "r":
                out.append("\r")
            elif nxt == "t":
                out.append("\t")
            elif nxt == "=":
                out.append("=")
            elif nxt == "#":
                out.append("#")
            elif nxt == "s":
                out.append(" ")
            else:
                raise ValueError(f"Unknown escape sequence: \\{nxt}")
            i += 2
        elif ch == "\\":
            raise ValueError("Dangling trailing backslash in locale line")
        else:
            out.append(ch)
            i += 1
    return "".join(out)


def write_locale_txt_template(result: dict[str, Any], out_txt_path: Path) -> int:
    """
    Export deduplicated extracted strings as a UTF-8 (no BOM), LF plain-text .txt
    locale template using canonical `<escaped-key> = <escaped-value>` lines.
    """
    lines: list[str] = [
        "# Milki Delivery Access - Extracted Game Strings Locale Template",
        "# Format: <escaped-key> = <escaped-value> (UTF-8 without BOM, LF)",
        "# Escapes: \\\\ (backslash), \\n (LF), \\r (CR), \\t (TAB), \\= (=), \\# (#), \\s (leading/trailing space)",
        "# Replace the right-hand side of each line with your translation.",
        "",
    ]
    seen: set[str] = set()
    written = 0
    for cat, entries in result["categories"].items():
        cat_lines: list[str] = []
        for entry in entries:
            text = entry["text"]
            if text in seen:
                continue
            seen.add(text)
            esc = escape_locale_txt(text)
            cat_lines.append(f"{esc} = {esc}")
            written += 1
        if cat_lines:
            lines.append(f"# --- {cat} ({len(cat_lines)}) ---")
            lines.extend(cat_lines)
            lines.append("")

    out_txt_path.parent.mkdir(parents=True, exist_ok=True)
    with out_txt_path.open("w", encoding="utf-8", newline="\n") as fh:
        fh.write("\n".join(lines))
    return written


def main() -> None:
    parser = argparse.ArgumentParser(description="Extract all game strings from Milki Delivery Demo.")
    parser.add_argument(
        "--data",
        default=r"C:\Program Files (x86)\Steam\steamapps\common\Milki Delivery Demo\MilkiDelivery_Data\data.unity3d",
        help="Path to data.unity3d",
    )
    parser.add_argument(
        "--source",
        default=r"C:\Users\User\MDAccess-work\decompiled-source",
        help="Path to decompiled C# source directory",
    )
    parser.add_argument(
        "--out",
        default=r"C:\Users\User\MDAccess-work\docs\extracted-game-strings.json",
        help="Output JSON file path",
    )
    parser.add_argument(
        "--out-txt",
        default=None,
        help="Optional output path for canonical plain-text .txt locale template (UTF-8 no BOM, LF)",
    )
    args = parser.parse_args()

    result = extract_from_unity3d(Path(args.data), Path(args.source))
    out_path = Path(args.out)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(json.dumps(result, indent=2, ensure_ascii=False), encoding="utf-8")

    meta = result["metadata"]
    print(f"Wrote {out_path}")
    print("Category counts:")
    for cat, cnt in meta["category_counts"].items():
        print(f"  {cat}: {cnt}")
    print(f"Total category entries: {meta['total_category_entries']}")
    print(f"Total unique strings across all categories: {meta['total_unique_strings_across_all_categories']}")

    if args.out_txt:
        out_txt_path = Path(args.out_txt)
        txt_count = write_locale_txt_template(result, out_txt_path)
        print(f"Wrote {out_txt_path} ({txt_count} unique .txt locale entries)")


if __name__ == "__main__":
    main()
