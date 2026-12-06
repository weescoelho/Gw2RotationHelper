using System.Collections.Generic;

namespace Gw2RotationHelper.Models
{
    public class RotationStep
    {
        public string Name { get; set; } = string.Empty;
        public string Slot { get; set; } = string.Empty;            // logical slot (Weapon1, Utility1, Profession1, etc.)
        public int? SkillId { get; set; }
        public string IconUrl { get; set; } = string.Empty;
        public List<int> AlternativeSkillIds { get; set; } = new List<int>();
        public List<string> AlternativeNames { get; set; } = new List<string>();
        public string KeybindLabel { get; set; } = string.Empty;
        public bool IsUnknown { get; set; }
        public string SourceToken { get; set; } = string.Empty;
        public string WeaponOrKit { get; set; } = string.Empty;
    }
}
