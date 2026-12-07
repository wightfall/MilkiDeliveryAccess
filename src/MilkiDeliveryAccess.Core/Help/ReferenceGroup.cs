using System;
using System.Collections.Generic;

namespace MilkiDeliveryAccess.Core.Help
{
    public sealed class ReferenceGroup
    {
        public string Id { get; }
        public string TitleKey { get; }
        public IReadOnlyList<ReferenceEntry> Entries { get; }

        public ReferenceGroup(string id, string titleKey, IReadOnlyList<ReferenceEntry> entries)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            TitleKey = titleKey ?? throw new ArgumentNullException(nameof(titleKey));
            Entries = entries ?? throw new ArgumentNullException(nameof(entries));
        }
    }
}
