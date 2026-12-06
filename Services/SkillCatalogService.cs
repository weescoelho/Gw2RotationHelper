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

namespace Gw2RotationHelper.Services
{
    public class SkillCatalogService
    {
        private static readonly Logger Logger = Logger.GetLogger<SkillCatalogService>();
        private readonly Gw2ApiManager _gw2ApiManager;
        private readonly DirectoriesManager _directoriesManager;

        private readonly Dictionary<string, ProfessionSkillCache> _cacheByProfession =
            new Dictionary<string, ProfessionSkillCache>(StringComparer.OrdinalIgnoreCase);
        private readonly object _sync = new object();

        public SkillCatalogService(Gw2ApiManager gw2ApiManager, DirectoriesManager directoriesManager)
        {
            _gw2ApiManager = gw2ApiManager;
            _directoriesManager = directoriesManager;
        }

        public async Task EnsureProfessionLoadedAsync(string profession)
        {
            if (string.IsNullOrWhiteSpace(profession)) return;
            profession = NormalizeProfession(profession);

            lock (_sync)
            {
                if (_cacheByProfession.ContainsKey(profession)) return;
            }

            var loaded = LoadCacheFromDisk(profession);
            if (loaded != null)
            {
                lock (_sync) { _cacheByProfession[profession] = loaded; }
                return;
            }

            try
            {
                var fetched = await FetchProfessionCacheAsync(profession).ConfigureAwait(false);
                if (fetched != null)
                {
                    lock (_sync) { _cacheByProfession[profession] = fetched; }
                    SaveCacheToDisk(profession, fetched);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, $"Failed to fetch skill catalog for profession '{profession}'. Using empty cache.");
                lock (_sync)
                {
                    if (!_cacheByProfession.ContainsKey(profession))
                        _cacheByProfession[profession] = new ProfessionSkillCache { Profession = profession };
                }
            }
        }

        public CachedSkill ResolveByName(string profession, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var cache = GetCache(profession);
            if (cache == null) return null;

            var key = NormalizeName(name);
            if (cache.SkillsByName.TryGetValue(key, out var skill)) return skill;

            return cache.SkillsByName
                .Where(kvp => kvp.Key.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0
                           || key.IndexOf(kvp.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(kvp => kvp.Value)
                .FirstOrDefault();
        }

        public CachedSkill ResolveWeaponSlot(string profession, string weaponType, int slotNumber)
        {
            var cache = GetCache(profession);
            if (cache == null) return null;
            var weapon = NormalizeWeaponOrKit(weaponType);
            var slotName = $"Weapon_{slotNumber}";

            if (cache.WeaponSlotIndex.TryGetValue(MakeWeaponSlotKey(weapon, slotName), out var id)
                && cache.SkillsById.TryGetValue(id, out var skill))
            {
                return skill;
            }

            return cache.SkillsById.Values.FirstOrDefault(s =>
                string.Equals(NormalizeWeaponOrKit(s.WeaponType), weapon, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.Slot, slotName, StringComparison.OrdinalIgnoreCase));
        }

        public CachedSkill ResolveKitSlot(string profession, string kitName, int slotNumber)
        {
            var cache = GetCache(profession);
            if (cache == null) return null;
            var kit = NormalizeWeaponOrKit(kitName);
            var slotName = $"Weapon_{slotNumber}";

            if (cache.KitSlotIndex.TryGetValue(MakeWeaponSlotKey(kit, slotName), out var id)
                && cache.SkillsById.TryGetValue(id, out var skill))
            {
                return skill;
            }

            return cache.SkillsById.Values.FirstOrDefault(s =>
                string.Equals(s.Slot, slotName, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(NormalizeWeaponOrKit(s.BundleName), kit, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(s.Name) && s.Name.IndexOf(kit, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (!string.IsNullOrWhiteSpace(s.BundleName) && kit.IndexOf(NormalizeWeaponOrKit(s.BundleName), StringComparison.OrdinalIgnoreCase) >= 0)));
        }

        public string GetStatus(string profession)
        {
            var cache = GetCache(profession);
            if (cache == null) return "Skill catalog: not loaded";
            return $"Skill catalog: {cache.SkillsById.Count} skills cached for {cache.Profession}";
        }

        private ProfessionSkillCache GetCache(string profession)
        {
            if (string.IsNullOrWhiteSpace(profession)) return null;
            lock (_sync)
            {
                _cacheByProfession.TryGetValue(NormalizeProfession(profession), out var cache);
                return cache;
            }
        }

        private async Task<ProfessionSkillCache> FetchProfessionCacheAsync(string profession)
        {
            var cache = new ProfessionSkillCache { Profession = profession };
            var client = _gw2ApiManager?.Gw2ApiClient;
            if (client == null) return cache;

            Profession prof = null;
            try { prof = await client.V2.Professions.GetAsync(profession).ConfigureAwait(false); }
            catch (Exception ex) { Logger.Warn(ex, $"Could not fetch profession '{profession}'. Falling back to name-only resolution."); }

            var skillIds = new HashSet<int>();
            if (prof?.Weapons != null)
            {
                foreach (var weaponKvp in prof.Weapons)
                {
                    var weaponName = weaponKvp.Key;
                    var weapon = weaponKvp.Value;
                    if (weapon?.Skills == null) continue;
                    foreach (var ws in weapon.Skills)
                    {
                        if (ws?.Id == null) continue;
                        skillIds.Add(ws.Id);
                        var key = MakeWeaponSlotKey(NormalizeWeaponOrKit(weaponName), ws.Slot?.ToString() ?? string.Empty);
                        cache.WeaponSlotIndex[key] = ws.Id;
                    }
                }
            }

            if (prof?.Skills != null)
            {
                foreach (var ps in prof.Skills)
                {
                    if (ps?.Id != null) skillIds.Add(ps.Id);
                }
            }

            var idList = skillIds.ToList();
            const int chunkSize = 100;
            for (int i = 0; i < idList.Count; i += chunkSize)
            {
                var chunk = idList.Skip(i).Take(chunkSize).ToList();
                try
                {
                    var skills = await client.V2.Skills.ManyAsync(chunk).ConfigureAwait(false);
                    foreach (var s in skills)
                    {
                        AddSkill(cache, s, profession);
                        if (s.BundleSkills != null)
                        {
                            foreach (var bundleId in s.BundleSkills)
                            {
                                if (bundleId != 0 && !cache.SkillsById.ContainsKey(bundleId))
                                {
                                    try
                                    {
                                        var bs = await client.V2.Skills.GetAsync(bundleId).ConfigureAwait(false);
                                        AddSkill(cache, bs, profession, bundleName: s.Name);
                                    }
                                    catch (Exception ex) { Logger.Debug(ex, $"Failed to fetch bundle skill {bundleId}."); }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex) { Logger.Warn(ex, $"Failed to fetch skill chunk for profession '{profession}'."); }
              }

            foreach (var skill in cache.SkillsById.Values)
            {
                if (!string.IsNullOrWhiteSpace(skill.BundleName) && !string.IsNullOrWhiteSpace(skill.Slot))
                {
                    var key = MakeWeaponSlotKey(NormalizeWeaponOrKit(skill.BundleName), skill.Slot);
                    if (!cache.KitSlotIndex.ContainsKey(key)) cache.KitSlotIndex[key] = skill.Id;
                }
            }

            return cache;
        }

        private static void AddSkill(ProfessionSkillCache cache, Skill skill, string profession, string bundleName = null)
        {
            if (skill == null) return;
            var cached = new CachedSkill
            {
                Id = skill.Id,
                Name = skill.Name ?? string.Empty,
                Slot = skill.Slot?.ToString() ?? string.Empty,
                Type = skill.Type?.ToString() ?? string.Empty,
                WeaponType = skill.WeaponType?.ToString() ?? string.Empty,
                Profession = profession,
                IconUrl = skill.Icon?.Url?.ToString() ?? string.Empty,
                BundleName = bundleName ?? string.Empty,
                PrevChain = skill.PrevChain,
                NextChain = skill.NextChain,
                Categories = skill.Categories?.ToArray() ?? Array.Empty<string>()
            };

            cache.SkillsById[cached.Id] = cached;
            var nameKey = NormalizeName(cached.Name);
            if (!string.IsNullOrWhiteSpace(nameKey) && !cache.SkillsByName.ContainsKey(nameKey))
            {
                cache.SkillsByName[nameKey] = cached;
            }
        }

        private string GetCachePath(string profession)
        {
            string dir = null;
            try { dir = _directoriesManager?.GetFullDirectoryPath("cache"); } catch { /* ignore */ }
            if (string.IsNullOrWhiteSpace(dir))
            {
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Blish HUD", "modules", "gw2-rotation-helper", "cache");
            }
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, $"skills-{NormalizeProfession(profession).ToLowerInvariant()}.json");
        }

        private ProfessionSkillCache LoadCacheFromDisk(string profession)
        {
            try
            {
                var path = GetCachePath(profession);
                if (!System.IO.File.Exists(path)) return null;
                var json = System.IO.File.ReadAllText(path);
                var dto = JsonConvert.DeserializeObject<ProfessionSkillCacheDto>(json);
                if (dto == null) return null;
                return dto.ToCache();
            }
            catch (Exception ex) { Logger.Warn(ex, $"Failed to load skill cache for '{profession}'."); return null; }
        }

        private void SaveCacheToDisk(string profession, ProfessionSkillCache cache)
        {
            try
            {
                var path = GetCachePath(profession);
                var dto = ProfessionSkillCacheDto.FromCache(cache);
                var json = JsonConvert.SerializeObject(dto, Formatting.None);
                System.IO.File.WriteAllText(path, json);
            }
            catch (Exception ex) { Logger.Warn(ex, $"Failed to save skill cache for '{profession}'."); }
        }

        public static string NormalizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var n = name.Trim();
            int paren = n.IndexOf('(');
            if (paren >= 0) n = n.Substring(0, paren).Trim();
            return n.ToLowerInvariant();
        }

        public static string NormalizeProfession(string profession) => string.IsNullOrWhiteSpace(profession) ? string.Empty : profession.Trim();
        public static string NormalizeWeaponOrKit(string value) => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        private static string MakeWeaponSlotKey(string weaponOrKit, string slot) => NormalizeWeaponOrKit(weaponOrKit).ToLowerInvariant() + "|" + (slot ?? string.Empty).ToLowerInvariant();

        private class ProfessionSkillCache
        {
            public string Profession { get; set; } = string.Empty;
            public Dictionary<int, CachedSkill> SkillsById { get; set; } = new Dictionary<int, CachedSkill>();
            public Dictionary<string, CachedSkill> SkillsByName { get; set; } = new Dictionary<string, CachedSkill>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, int> WeaponSlotIndex { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, int> KitSlotIndex { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        private class ProfessionSkillCacheDto
        {
            public string Profession { get; set; } = string.Empty;
            public List<CachedSkill> Skills { get; set; } = new List<CachedSkill>();
            public Dictionary<string, int> WeaponSlotIndex { get; set; } = new Dictionary<string, int>();
            public Dictionary<string, int> KitSlotIndex { get; set; } = new Dictionary<string, int>();

            public static ProfessionSkillCacheDto FromCache(ProfessionSkillCache cache)
            {
                return new ProfessionSkillCacheDto
                {
                    Profession = cache.Profession,
                    Skills = cache.SkillsById.Values.ToList(),
                    WeaponSlotIndex = new Dictionary<string, int>(cache.WeaponSlotIndex),
                    KitSlotIndex = new Dictionary<string, int>(cache.KitSlotIndex)
                };
            }

            public ProfessionSkillCache ToCache()
            {
                var cache = new ProfessionSkillCache { Profession = Profession ?? string.Empty };
                if (WeaponSlotIndex != null) cache.WeaponSlotIndex = new Dictionary<string, int>(WeaponSlotIndex, StringComparer.OrdinalIgnoreCase);
                if (KitSlotIndex != null) cache.KitSlotIndex = new Dictionary<string, int>(KitSlotIndex, StringComparer.OrdinalIgnoreCase);
                if (Skills != null)
                {
                    foreach (var s in Skills)
                    {
                        if (s == null) continue;
                        cache.SkillsById[s.Id] = s;
                        var key = NormalizeName(s.Name);
                        if (!string.IsNullOrWhiteSpace(key) && !cache.SkillsByName.ContainsKey(key))
                            cache.SkillsByName[key] = s;
                    }
                }
                return cache;
            }
        }
    }
}
