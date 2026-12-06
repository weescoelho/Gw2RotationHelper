using System;

namespace Gw2RotationHelper.Models
{
    public class CachedSkill
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Slot { get; set; } = string.Empty;        // e.g. Weapon_1, Heal, Utility, Elite, Profession_1
        public string Type { get; set; } = string.Empty;        // e.g. Weapon, Heal, Utility, Elite, Profession, Bundle
        public string WeaponType { get; set; } = string.Empty;  // e.g. Spear, Rifle, None
        public string Profession { get; set; } = string.Empty;
        public string IconUrl { get; set; } = string.Empty;
        public string BundleName { get; set; } = string.Empty;
        public int? PrevChain { get; set; }
        public int? NextChain { get; set; }
        public string[] Categories { get; set; } = Array.Empty<string>();
    }
}
