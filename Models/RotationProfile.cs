using System;
using System.Collections.Generic;

namespace Gw2RotationHelper.Models
{
    public class RotationProfile
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "New Profile";
        public string Profession { get; set; } = "Engineer";
        public string RotationText { get; set; } = string.Empty;
        public List<RotationStep> Steps { get; set; } = new List<RotationStep>();
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class RotationProfileStore
    {
        public int SchemaVersion { get; set; } = 1;
        public string ActiveProfileId { get; set; } = string.Empty;
        public List<RotationProfile> Profiles { get; set; } = new List<RotationProfile>();
    }
}
