using System;
using System.Collections.Generic;

namespace Gw2RotationHelper.Models
{
    /// <summary>One configurable row of a rotation, e.g. label "Staff", sequence "Staff 2 > 3 > 4 > 5 > Swap".</summary>
    public class RotationLine
    {
        public string Label { get; set; } = string.Empty;
        public string Sequence { get; set; } = string.Empty;

        /// <summary>False for an opener: the line is played once and skipped when the rotation wraps around.</summary>
        public bool Loop { get; set; } = true;
    }

    public class RotationProfile
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "New Profile";
        public string Profession { get; set; } = "Engineer";

        public List<RotationLine> Lines { get; set; } = new List<RotationLine>();

        /// <summary>
        /// Manual key slot per step name (normalized), e.g. "flamethrower" -> "Utility2".
        /// Wins over whatever the parser inferred.
        /// </summary>
        public Dictionary<string, string> SlotOverrides { get; set; } = new Dictionary<string, string>();

        /// <summary>Schema 1 stored the whole rotation as one text blob. Converted to <see cref="Lines"/> on load.</summary>
        public string RotationText { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class RotationProfileStore
    {
        public int SchemaVersion { get; set; } = 2;
        public string ActiveProfileId { get; set; } = string.Empty;
        public List<RotationProfile> Profiles { get; set; } = new List<RotationProfile>();
    }
}
