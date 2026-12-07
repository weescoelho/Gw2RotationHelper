namespace Gw2RotationHelper.Models
{
    /// <summary>The few fields of a GW2 API skill this module needs, small enough to cache as JSON.</summary>
    public class CachedSkill
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Slot { get; set; } = string.Empty;        // API slot: Weapon_1, Heal, Utility, Elite, Profession_1
        public string Type { get; set; } = string.Empty;
        public string WeaponType { get; set; } = string.Empty;
        public string Profession { get; set; } = string.Empty;
        public string IconUrl { get; set; } = string.Empty;

        /// <summary>For a kit / shroud / transform skill: the skill that puts it on the bar.</summary>
        public string BundleName { get; set; } = string.Empty;
        public int BundleParentId { get; set; }
        /// <summary>Position 1-5 inside the kit / shroud.</summary>
        public int BundleSlot { get; set; }
    }
}
