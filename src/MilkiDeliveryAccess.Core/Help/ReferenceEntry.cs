using System;

namespace MilkiDeliveryAccess.Core.Help
{
    public sealed class ReferenceEntry
    {
        public string Id { get; }
        public string LabelKey { get; }
        public string DescriptionKey { get; }
        public SoundCueInfo? SoundCue { get; }

        public bool IsSoundCue => SoundCue != null;

        public ReferenceEntry(string id, string labelKey, string descriptionKey, SoundCueInfo? soundCue = null)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            LabelKey = labelKey ?? throw new ArgumentNullException(nameof(labelKey));
            DescriptionKey = descriptionKey ?? throw new ArgumentNullException(nameof(descriptionKey));
            SoundCue = soundCue;
        }
    }
}
