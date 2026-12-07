using System.Collections.Generic;

namespace Gw2RotationHelper.Models
{
    /// <summary>
    /// One entry of the queue. Built from the profile lines every time a profile is activated; never persisted.
    /// </summary>
    public class RotationStep
    {
        /// <summary>Skill name when resolved, otherwise what the user typed ("Spear 3", "Exit Shroud").</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Slots that advance past this step. Empty means "no key known": the engine walks over it.</summary>
        public List<LogicalSlot> Slots { get; set; } = new List<LogicalSlot>();

        public int? SkillId { get; set; }
        public string IconUrl { get; set; } = string.Empty;

        /// <summary>Weapon, kit or shroud this step belongs to ("Spear", "Flamethrower", "Shroud").</summary>
        public string Context { get; set; } = string.Empty;

        public string LineLabel { get; set; } = string.Empty;
        public int LineIndex { get; set; }

        /// <summary>True for steps of an opener line: played on the first pass only.</summary>
        public bool Once { get; set; }

        /// <summary>Key into <see cref="RotationProfile.SlotOverrides"/> for this step.</summary>
        public string OverrideKey { get; set; } = string.Empty;

        public string SourceToken { get; set; } = string.Empty;

        public bool HasIcon => !string.IsNullOrEmpty(IconUrl);
        public bool HasSlot => Slots != null && Slots.Count > 0;
    }
}
