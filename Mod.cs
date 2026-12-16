// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 白丝小猫娘 <whitesocks_crs@outlook.com>

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NoMagDebuff;

/// <summary>
/// User editable settings (mod root: config.json).
/// </summary>
public sealed class ModConfig
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("dryRun")] public bool DryRun { get; set; } = false;
    [JsonPropertyName("clearLoadUnloadModifier")] public bool ClearLoadUnloadModifier { get; set; } = true;
    [JsonPropertyName("clearCheckTimeModifier")] public bool ClearCheckTimeModifier { get; set; } = true;
    [JsonPropertyName("writeReport")] public bool WriteReport { get; set; } = true;
    [JsonPropertyName("reportFile")] public string ReportFile { get; set; } = "report.json";
}

/// <summary>
/// Server side "remove magazine debuffs".
///
/// Contract verified against SPTarkov.Server.Core.dll and Assembly-CSharp.dll (SPT 4.1.6 / EFT 0.16.9):
///   - SPTarkov.Server.Core.DI.IOnLoad   -> Task OnLoadAsync(CancellationToken)
///   - SPTarkov.Server.Core.DI.IOnUpdate -> Task&lt;bool&gt; OnUpdateAsync(long, CancellationToken)
///   - [Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]
///   - TemplateTable.Items : Dictionary&lt;MongoId, TemplateItem&gt;
///   - TemplateItem.Parent : MongoId, TemplateItem.Properties : TemplateItemProperties
///   - TemplateItemProperties.LoadUnloadModifier / CheckTimeModifier : positive = slower, negative = faster
///   - /client/items serialises TemplateTable.Items live, so an in-memory change needs no cache rebuild.
///
/// Only positive values of LoadUnloadModifier and CheckTimeModifier are zeroed.
/// Negative values (speed buffs) and every other stat (Ergonomics, MalfunctionChance, ...) are left untouched.
/// </summary>
[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]
public class NoMagDebuffMod : IOnLoad, IOnUpdate
{
    private const int MaxAncestorDepth = 24;

    // Magazine base templates (EFT 0.16.9):
    //   5448bc234bdc2d3c308b4569 = Magazine
    //   610720f290b75a49ff2e5e25 = CylinderMagazine
    private static readonly string[] MagazineBases =
    [
        "5448bc234bdc2d3c308b4569",
        "610720f290b75a49ff2e5e25"
    ];

    private readonly TemplateTable _templateTable;
    private readonly ISptLogger<NoMagDebuffMod> _logger;
    private readonly string _modDir;

    private ModConfig _config;
    private HashSet<string> _magazineBases = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _magazineCache = new(StringComparer.OrdinalIgnoreCase);

    private int _updateTicks;
    private bool _initialPassDone;

    public NoMagDebuffMod(TemplateTable templateTable, ISptLogger<NoMagDebuffMod> logger)
    {
        _templateTable = templateTable;
        _logger = logger;
        _modDir = System.IO.Path.GetDirectoryName(typeof(NoMagDebuffMod).Assembly.Location) ?? AppContext.BaseDirectory;
    }

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        _config = LoadConfig();
        _magazineBases = new HashSet<string>(MagazineBases, StringComparer.OrdinalIgnoreCase);
        _magazineCache.Clear();

        if (!_config.Enabled)
        {
            _logger.Warning("[NoMagDebuff] disabled by config (enabled=false)", null);
            return Task.CompletedTask;
        }

        var result = PatchPass("OnLoad");
        WriteReport(result, "OnLoad");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Other mods may inject or rewrite templates during their own load/update steps, so keep re-applying
    /// the cleanup for the first few update ticks and log any new hits.
    /// </summary>
    public Task<bool> OnUpdateAsync(long secondsSinceLastRun, CancellationToken cancellationToken)
    {
        if (_config is null || !_config.Enabled)
        {
            return Task.FromResult(true);
        }

        _updateTicks++;
        if (_updateTicks > 10)
        {
            return Task.FromResult(true);
        }

        var result = PatchPass($"OnUpdate#{_updateTicks}");
        if (!_initialPassDone || result.NewlyPatched > 0 || _updateTicks == 1)
        {
            WriteReport(result, $"OnUpdate#{_updateTicks}");
        }

        return Task.FromResult(true);
    }

    private sealed class ChangedTemplate
    {
        public string Tpl;
        public string Name;
        public string ShortName;
        public double? LoadBefore;
        public double? LoadAfter;
        public double? CheckBefore;
        public double? CheckAfter;
    }

    private sealed class PassResult
    {
        public string Label;
        public int ItemsScanned;
        public int MagazineTemplates;
        public int NewlyPatched;
        public int ChangedLoad;
        public int ChangedCheck;
        public int RemainingLoadPositive;
        public int RemainingCheckPositive;
        public int PreservedLoadNegative;
        public int PreservedCheckNegative;
        public List<ChangedTemplate> Changed = [];
    }

    private PassResult PatchPass(string label)
    {
        var res = new PassResult { Label = label };
        var items = _templateTable?.Items;

        if (items is null || items.Count == 0)
        {
            _logger.Warning("[NoMagDebuff] TemplateTable.Items is empty - database not loaded?", null);
            return res;
        }

        foreach (var pair in items)
        {
            var id = pair.Key.ToString();
            var item = pair.Value;
            if (item?.Properties is null)
            {
                continue;
            }

            res.ItemsScanned++;

            if (!IsMagazineTemplate(pair.Key, items))
            {
                continue;
            }

            // Skip the abstract base nodes themselves; only concrete magazines are real items.
            if (_magazineBases.Contains(id))
            {
                continue;
            }

            res.MagazineTemplates++;
            var props = item.Properties;

            var load = props.LoadUnloadModifier;
            var check = props.CheckTimeModifier;

            var loadChanged = false;
            var checkChanged = false;

            if (_config.ClearLoadUnloadModifier && load > 0)
            {
                loadChanged = true;
                if (!_config.DryRun)
                {
                    props.LoadUnloadModifier = 0;
                }
            }

            if (_config.ClearCheckTimeModifier && check > 0)
            {
                checkChanged = true;
                if (!_config.DryRun)
                {
                    props.CheckTimeModifier = 0;
                }
            }

            if (loadChanged || checkChanged)
            {
                res.NewlyPatched++;
                if (loadChanged) res.ChangedLoad++;
                if (checkChanged) res.ChangedCheck++;

                res.Changed.Add(new ChangedTemplate
                {
                    Tpl = id,
                    Name = item.Name,
                    ShortName = props.ShortName,
                    LoadBefore = load,
                    LoadAfter = loadChanged && !_config.DryRun ? 0 : load,
                    CheckBefore = check,
                    CheckAfter = checkChanged && !_config.DryRun ? 0 : check
                });
            }

            var loadAfter = props.LoadUnloadModifier ?? 0;
            var checkAfter = props.CheckTimeModifier ?? 0;

            if (loadAfter > 0) res.RemainingLoadPositive++;
            if (checkAfter > 0) res.RemainingCheckPositive++;
            if (loadAfter < 0) res.PreservedLoadNegative++;
            if (checkAfter < 0) res.PreservedCheckNegative++;
        }

        if (!_initialPassDone)
        {
            _initialPassDone = true;
            _logger.Info(
                $"[NoMagDebuff] pass '{label}': scanned={res.ItemsScanned} magazines={res.MagazineTemplates} patched={res.NewlyPatched} (load={res.ChangedLoad} check={res.ChangedCheck}) remainingPositive=(load={res.RemainingLoadPositive} check={res.RemainingCheckPositive}) preservedNegative=(load={res.PreservedLoadNegative} check={res.PreservedCheckNegative}) dryRun={_config.DryRun}",
                null);
        }
        else if (res.NewlyPatched > 0)
        {
            _logger.Info($"[NoMagDebuff] pass '{label}': +{res.NewlyPatched} patched (load={res.ChangedLoad} check={res.ChangedCheck})", null);
        }

        return res;
    }

    /// <summary>
    /// True when the template is, or descends from, a known magazine base template.
    /// </summary>
    private bool IsMagazineTemplate(MongoId id, Dictionary<MongoId, TemplateItem> items)
    {
        var idText = id.ToString();
        if (_magazineCache.TryGetValue(idText, out var cached))
        {
            return cached;
        }

        var result = false;
        var current = id;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var depth = 0; depth < MaxAncestorDepth; depth++)
        {
            if (!seen.Add(current.ToString()))
            {
                break;
            }

            if (!items.TryGetValue(current, out var node) || node is null)
            {
                break;
            }

            if (_magazineBases.Contains(node.Id.ToString()))
            {
                result = true;
                break;
            }

            if (node.Parent.IsEmpty)
            {
                break;
            }

            current = node.Parent;
        }

        _magazineCache[idText] = result;
        return result;
    }

    private void WriteReport(PassResult res, string label)
    {
        if (_config is null || !_config.WriteReport)
        {
            return;
        }

        try
        {
            var report = new
            {
                generatedAt = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
                label,
                dryRun = _config.DryRun,
                itemsScanned = res.ItemsScanned,
                magazineTemplates = res.MagazineTemplates,
                patched = res.NewlyPatched,
                changedLoadUnload = res.ChangedLoad,
                changedCheckTime = res.ChangedCheck,
                remainingPositiveLoadUnload = res.RemainingLoadPositive,
                remainingPositiveCheckTime = res.RemainingCheckPositive,
                preservedNegativeLoadUnload = res.PreservedLoadNegative,
                preservedNegativeCheckTime = res.PreservedCheckNegative,
                changed = res.Changed.Select(c => new
                {
                    tpl = c.Tpl,
                    name = c.Name,
                    shortName = c.ShortName,
                    loadBefore = c.LoadBefore,
                    loadAfter = c.LoadAfter,
                    checkBefore = c.CheckBefore,
                    checkAfter = c.CheckAfter
                }).ToList()
            };

            var reportFileName = string.IsNullOrWhiteSpace(_config.ReportFile) ? "report.json" : _config.ReportFile;
            if (_config.DryRun)
            {
                reportFileName = "dry-" + reportFileName;
            }

            var path = System.IO.Path.Combine(_modDir, reportFileName);
            var json = JsonSerializer.Serialize(report, ReportJsonOptions);
            File.WriteAllText(path, json);
        }
        catch (Exception ex)
        {
            _logger.Warning($"[NoMagDebuff] could not write report: {ex.Message}", null);
        }
    }

    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private ModConfig LoadConfig()
    {
        try
        {
            var path = System.IO.Path.Combine(_modDir, "config.json");
            if (!File.Exists(path))
            {
                var defaults = new ModConfig();
                try
                {
                    File.WriteAllText(path, JsonSerializer.Serialize(defaults, ReportJsonOptions));
                    _logger.Info("[NoMagDebuff] wrote default config.json", null);
                }
                catch (Exception ex)
                {
                    _logger.Warning($"[NoMagDebuff] could not write default config.json: {ex.Message}", null);
                }

                return defaults;
            }

            var text = File.ReadAllText(path);
            return JsonSerializer.Deserialize<ModConfig>(text, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                   ?? new ModConfig();
        }
        catch (Exception ex)
        {
            _logger.Error($"[NoMagDebuff] failed to read config.json, using defaults: {ex.Message}", null);
            return new ModConfig();
        }
    }
}

/// <summary>
/// SPT 4.1.6 does not read package.json: ModLoader looks for the single IModMetadata implementation in the
/// assembly, instantiates it with Activator.CreateInstance and validates ModGuid/Name/Author/License.
/// </summary>
public class NoMagDebuffMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.work.nomagdebuff";
    public string Name { get; init; } = "No Magazine Debuff";
    public string Author { get; init; } = "白丝小猫娘 <whitesocks_crs@outlook.com>";
    public List<string> Contributors { get; init; } = [];
    public SemanticVersioning.Version Version { get; init; } = SemanticVersioning.Version.Parse("0.1.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~4.1.0");
    public bool HasPrepatcher { get; init; }
    public List<string> Incompatibilities { get; init; } = [];
    public Dictionary<string, SemanticVersioning.Range> ModDependencies { get; init; } = [];
    public string Url { get; init; } = "https://github.com/WS-CatGirl/SPT-NoMagDebuff";
    public string License { get; init; } = "MIT";
}
