using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Blish_HUD;
using Blish_HUD.Modules.Managers;
using Gw2Sharp.WebApi.V2.Models;
using Newtonsoft.Json;
using Gw2RotationHelper.Models;
using Gw2RotationHelper.Parsers;

namespace Gw2RotationHelper.Services
{
    /// <summary>
    /// Names and icons of a profession's skills, fetched once from the GW2 API and cached on disk.
    ///
    /// Every lookup here is exact or returns null. A missing icon is harmless (the overlay shows the slot
    /// number instead); a guessed one shows the player a skill from the wrong spec.
    /// </summary>
    public class SkillCatalogService : ISkillLookup
    {
        private const int CacheVersion = 3;
        private static readonly Logger Logger = Logger.GetLogger<SkillCatalogService>();

        private readonly Gw2ApiManager _gw2ApiManager;
        private readonly DirectoriesManager _directoriesManager;
        private readonly Dictionary<string, ProfessionCatalog> _catalogs = new Dictionary<string, ProfessionCatalog>(StringComparer.OrdinalIgnoreCase);
        private readonly object _sync = new object();

        public SkillCatalogService(Gw2ApiManager gw2ApiManager, DirectoriesManager directoriesManager)
        {
            _gw2ApiManager = gw2ApiManager;
            _directoriesManager = directoriesManager;
        }

        public bool IsLoaded(string profession) => GetCatalog(profession) != null;

        public async Task EnsureProfessionLoadedAsync(string profession)
        {
            if (string.IsNullOrWhiteSpace(profession)) return;
            profession = profession.Trim();
            if (IsLoaded(profession)) return;

            var catalog = LoadFromDisk(profession);
            if (catalog == null)
            {
                try
                {
                    catalog = await FetchAsync(profession).ConfigureAwait(false);
                    if (catalog != null) SaveToDisk(profession, catalog);
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, $"Failed to fetch skills for '{profession}'. Steps will show slot numbers instead of icons.");
                }
            }

            // Nothing is remembered on failure, so the next activation tries again.
            if (catalog != null && catalog.SkillsById.Count > 0)
                lock (_sync) { _catalogs[profession] = catalog; }
        }

        public CachedSkill FindByName(string profession, string name)
        {
            var catalog = GetCatalog(profession);
            var key = RotationDslParser.NormalizeKey(name);
            if (catalog == null || key.Length == 0) return null;

            if (catalog.ByName.TryGetValue(key, out var skill)) return skill;

            // "Obliterate" for "Offensive Protocol: Obliterate", but only when exactly one skill ends that way.
            return catalog.BySuffix.TryGetValue(key, out var matches) && matches.Count == 1 ? matches[0] : null;
        }

        public CachedSkill FindWeaponSlot(string profession, string weapon, int slotNumber)
        {
            var catalog = GetCatalog(profession);
            if (catalog == null || string.IsNullOrWhiteSpace(weapon)) return null;

            var weaponKey = RotationDslParser.NormalizeKey(weapon);
            if (catalog.WeaponSlots.TryGetValue(weaponKey + "|" + slotNumber, out var id) && catalog.SkillsById.TryGetValue(id, out var skill))
                return skill;
            return null;
        }

        public CachedSkill FindContextSlot(string profession, string context, int slotNumber)
        {
            var catalog = GetCatalog(profession);
            var contextKey = ResolveContextKey(catalog, context);
            if (contextKey == null) return null;
            return catalog.ContextSlots.TryGetValue(contextKey + "|" + slotNumber, out var skill) ? skill : null;
        }

        public CachedSkill FindContextEntry(string profession, string context)
        {
            var catalog = GetCatalog(profession);
            var contextKey = ResolveContextKey(catalog, context);
            if (contextKey == null) return null;
            return catalog.ContextEntries.TryGetValue(contextKey, out var skill) ? skill : null;
        }

        /// <summary>
        /// Maps what the user typed to a kit/shroud we know: the exact name, the name plus "Kit"
        /// ("Grenade" -> "Grenade Kit"), or a partial name that fits exactly one ("Shroud" when the
        /// profession has a single shroud). Anything ambiguous is null.
        /// </summary>
        private static string ResolveContextKey(ProfessionCatalog catalog, string context)
        {
            var key = RotationDslParser.NormalizeKey(context);
            if (catalog == null || key.Length == 0) return null;
            if (catalog.ContextEntries.ContainsKey(key)) return key;
            if (catalog.ContextEntries.ContainsKey(key + "kit")) return key + "kit";

            var partial = catalog.ContextEntries.Keys.Where(k => k.Contains(key)).ToList();
            return partial.Count == 1 ? partial[0] : null;
        }

        private ProfessionCatalog GetCatalog(string profession)
        {
            if (string.IsNullOrWhiteSpace(profession)) return null;
            lock (_sync)
            {
                _catalogs.TryGetValue(profession.Trim(), out var catalog);
                return catalog;
            }
        }

        private async Task<ProfessionCatalog> FetchAsync(string profession)
        {
            var client = _gw2ApiManager?.Gw2ApiClient;
            if (client == null) return null;

            var prof = await client.V2.Professions.GetAsync(profession).ConfigureAwait(false);
            var data = new CatalogData { Version = CacheVersion, Profession = profession };
            var rootIds = new HashSet<int>();

            if (prof?.Weapons != null)
            {
                foreach (var weapon in prof.Weapons)
                {
                    if (weapon.Value?.Skills == null) continue;
                    foreach (var ws in weapon.Value.Skills)
                    {
                        rootIds.Add(ws.Id);
                        int number = SlotNumber(ws.Slot.ToString());
                        if (number > 0) data.WeaponSlots[RotationDslParser.NormalizeKey(weapon.Key) + "|" + number] = ws.Id;
                    }
                }
            }
            if (prof?.Skills != null)
                foreach (var ps in prof.Skills) rootIds.Add(ps.Id);

            var roots = await FetchSkillsAsync(client, rootIds).ConfigureAwait(false);
            foreach (var skill in roots) data.Skills.Add(ToCached(skill, profession));

            // Second wave: what a skill turns the bar into (kits, shrouds, transforms) and what it flips to.
            var childIds = new HashSet<int>();
            var parentOf = new Dictionary<int, KeyValuePair<Skill, int>>();
            foreach (var parent in roots)
            {
                var children = (parent.BundleSkills ?? Enumerable.Empty<int>()).Concat(parent.TransformSkills ?? Enumerable.Empty<int>()).ToList();
                for (int i = 0; i < children.Count; i++)
                {
                    if (children[i] == 0) continue;
                    childIds.Add(children[i]);
                    if (!parentOf.ContainsKey(children[i])) parentOf[children[i]] = new KeyValuePair<Skill, int>(parent, i + 1);
                }
                if (parent.FlipSkill.HasValue) childIds.Add(parent.FlipSkill.Value);
                if (parent.ToolbeltSkill.HasValue) childIds.Add(parent.ToolbeltSkill.Value);
            }
            childIds.ExceptWith(rootIds);

            foreach (var skill in await FetchSkillsAsync(client, childIds).ConfigureAwait(false))
            {
                var cached = ToCached(skill, profession);
                if (parentOf.TryGetValue(skill.Id, out var parent))
                {
                    cached.BundleName = parent.Key.Name ?? string.Empty;
                    cached.BundleParentId = parent.Key.Id;
                    // Shroud skills are not always tagged Weapon_N; their order in the list is the bar order.
                    int number = SlotNumber(cached.Slot);
                    cached.BundleSlot = number > 0 ? number : parent.Value;
                }
                data.Skills.Add(cached);
            }

            await AddUnlistedSkillsAsync(client, data, profession).ConfigureAwait(false);

            Logger.Info($"Fetched {data.Skills.Count} skills for {profession}.");
            return ProfessionCatalog.Build(data);
        }

        /// <summary>
        /// Some skills are not reachable from the profession at all: the Amalgam morph skills
        /// ("Offensive Protocol: Obliterate") have no profession in the API. So the rest of the skill list
        /// is scanned once and whatever belongs to this profession, or to nobody, is kept for name lookups.
        /// They are added last, so a real profession skill always wins a name clash.
        /// </summary>
        private static async Task AddUnlistedSkillsAsync(Gw2Sharp.WebApi.IGw2WebApiClient client, CatalogData data, string profession)
        {
            try
            {
                var known = new HashSet<int>(data.Skills.Select(s => s.Id));
                var allIds = await client.V2.Skills.IdsAsync().ConfigureAwait(false);
                var others = await FetchSkillsAsync(client, allIds.Where(id => !known.Contains(id))).ConfigureAwait(false);

                foreach (var skill in others)
                {
                    if (string.IsNullOrWhiteSpace(skill.Name) || skill.Icon == null) continue;
                    var owners = skill.Professions;
                    bool unowned = owners == null || owners.Count == 0;
                    if (unowned || owners.Any(p => string.Equals(p, profession, StringComparison.OrdinalIgnoreCase)))
                        data.Skills.Add(ToCached(skill, profession));
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Could not scan the full skill list. Skills outside the profession list will have no icon.");
            }
        }

        private static async Task<List<Skill>> FetchSkillsAsync(Gw2Sharp.WebApi.IGw2WebApiClient client, IEnumerable<int> ids)
        {
            var result = new List<Skill>();
            var list = ids.Distinct().ToList();
            const int chunkSize = 150;
            for (int i = 0; i < list.Count; i += chunkSize)
            {
                var chunk = list.Skip(i).Take(chunkSize).ToList();
                try { result.AddRange(await client.V2.Skills.ManyAsync(chunk).ConfigureAwait(false)); }
                catch (Exception ex) { Logger.Warn(ex, "Failed to fetch a batch of skills."); }
            }
            return result;
        }

        private static CachedSkill ToCached(Skill skill, string profession)
        {
            return new CachedSkill
            {
                Id = skill.Id,
                Name = skill.Name ?? string.Empty,
                Slot = skill.Slot?.ToString() ?? string.Empty,
                Type = skill.Type?.ToString() ?? string.Empty,
                WeaponType = skill.WeaponType?.ToString() ?? string.Empty,
                Profession = profession,
                IconUrl = skill.Icon?.Url?.ToString() ?? string.Empty
            };
        }

        /// <summary>"Weapon_3" -> 3. Zero for anything that is not a weapon bar slot.</summary>
        private static int SlotNumber(string apiSlot)
        {
            if (string.IsNullOrEmpty(apiSlot)) return 0;
            var s = apiSlot.Replace("_", string.Empty);
            if (s.StartsWith("Weapon", StringComparison.OrdinalIgnoreCase) && s.Length == 7 && char.IsDigit(s[6])) return s[6] - '0';
            return 0;
        }

        private string GetCachePath(string profession)
        {
            string dir = null;
            try { dir = _directoriesManager?.GetFullDirectoryPath("cache"); } catch { /* directory not registered: use the fallback */ }
            if (string.IsNullOrWhiteSpace(dir))
            {
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Blish HUD", "modules", "gw2-rotation-helper", "cache");
            }
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, $"skills-v{CacheVersion}-{profession.ToLowerInvariant()}.json");
        }

        private ProfessionCatalog LoadFromDisk(string profession)
        {
            try
            {
                var path = GetCachePath(profession);
                if (!System.IO.File.Exists(path)) return null;
                var data = JsonConvert.DeserializeObject<CatalogData>(System.IO.File.ReadAllText(path));
                if (data == null || data.Version != CacheVersion || data.Skills == null || data.Skills.Count == 0) return null;
                return ProfessionCatalog.Build(data);
            }
            catch (Exception ex) { Logger.Warn(ex, $"Failed to load skill cache for '{profession}'."); return null; }
        }

        private void SaveToDisk(string profession, ProfessionCatalog catalog)
        {
            try
            {
                if (catalog.SkillsById.Count == 0) return;
                System.IO.File.WriteAllText(GetCachePath(profession), JsonConvert.SerializeObject(catalog.Data, Formatting.None));
            }
            catch (Exception ex) { Logger.Warn(ex, $"Failed to save skill cache for '{profession}'."); }
        }

        /// <summary>What is written to disk.</summary>
        private class CatalogData
        {
            public int Version { get; set; }
            public string Profession { get; set; } = string.Empty;
            public List<CachedSkill> Skills { get; set; } = new List<CachedSkill>();
            /// <summary>"spear|3" -> skill id.</summary>
            public Dictionary<string, int> WeaponSlots { get; set; } = new Dictionary<string, int>();
        }

        /// <summary>The same data, indexed for lookups.</summary>
        private class ProfessionCatalog
        {
            public CatalogData Data;
            public readonly Dictionary<int, CachedSkill> SkillsById = new Dictionary<int, CachedSkill>();
            public readonly Dictionary<string, CachedSkill> ByName = new Dictionary<string, CachedSkill>();
            public readonly Dictionary<string, List<CachedSkill>> BySuffix = new Dictionary<string, List<CachedSkill>>();
            public readonly Dictionary<string, int> WeaponSlots = new Dictionary<string, int>();
            public readonly Dictionary<string, CachedSkill> ContextEntries = new Dictionary<string, CachedSkill>();
            public readonly Dictionary<string, CachedSkill> ContextSlots = new Dictionary<string, CachedSkill>();

            public static ProfessionCatalog Build(CatalogData data)
            {
                var catalog = new ProfessionCatalog { Data = data };
                foreach (var skill in data.Skills.Where(s => s != null))
                {
                    catalog.SkillsById[skill.Id] = skill;

                    var nameKey = RotationDslParser.NormalizeKey(skill.Name);
                    if (nameKey.Length == 0) continue;
                    if (!catalog.ByName.ContainsKey(nameKey)) catalog.ByName[nameKey] = skill;

                    int colon = skill.Name.LastIndexOf(':');
                    if (colon >= 0)
                    {
                        var suffix = RotationDslParser.NormalizeKey(skill.Name.Substring(colon + 1));
                        if (suffix.Length > 0)
                        {
                            if (!catalog.BySuffix.TryGetValue(suffix, out var list)) catalog.BySuffix[suffix] = list = new List<CachedSkill>();
                            if (!list.Any(s => s.Name == skill.Name)) list.Add(skill);
                        }
                    }
                }

                if (data.WeaponSlots != null)
                    foreach (var kvp in data.WeaponSlots) catalog.WeaponSlots[kvp.Key] = kvp.Value;

                foreach (var child in data.Skills.Where(s => s != null && s.BundleParentId != 0))
                {
                    if (!catalog.SkillsById.TryGetValue(child.BundleParentId, out var parent)) continue;
                    var contextKey = RotationDslParser.NormalizeKey(parent.Name);
                    if (contextKey.Length == 0) continue;
                    catalog.ContextEntries[contextKey] = parent;
                    var slotKey = contextKey + "|" + child.BundleSlot;
                    if (!catalog.ContextSlots.ContainsKey(slotKey)) catalog.ContextSlots[slotKey] = child;
                }
                return catalog;
            }
        }
    }
}
