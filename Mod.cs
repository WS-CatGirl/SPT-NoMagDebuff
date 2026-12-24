// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 WS-CatGirl（路边一只萝莉控芙芙）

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
    [JsonPropertyName("clearNegativeErgonomics")] public bool ClearNegativeErgonomics { get; set; } = false;
    [JsonPropertyName("writeReport")] public bool WriteReport { get; set; } = true;
    [JsonPropertyName("reportFile")] public string ReportFile { get; set; } = "report.json";
}

/// <summary>
/// Server side "remove magazine debuffs".
///
/// Server contract verified against SPTarkov.Server.Core.dll (SPT 5.0.0 / EFT 1.3.5.1):
///   - SPTarkov.Server.Core.DI.IOnLoad   -> Task OnLoadAsync(CancellationToken)
///   - SPTarkov.Server.Core.DI.IOnUpdate -> Task&lt;bool&gt; OnUpdateAsync(long, CancellationToken)
///   - [Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]
///   - TemplateTable.Items : Dictionary&lt;MongoId, TemplateItem&gt;
///   - TemplateItem.Parent : MongoId, TemplateItem.Properties : TemplateItemProperties
///   - TemplateItemProperties.LoadUnloadModifier / CheckTimeModifier : positive = slower, negative = faster
///   - TemplateItemProperties.Ergonomics : negative = worse handling, positive = better handling
///   - /client/items serialises TemplateTable.Items live, so an in-memory change needs no cache rebuild.
///
/// The 5.0 client is IL2CPP with encrypted metadata, so the client-side load/check formula could not be
/// statically re-verified; the server template fields keep the same names and semantics as in 4.1.6.
///
/// Only positive values of LoadUnloadModifier and CheckTimeModifier are zeroed, and negative Ergonomics on
/// magazine templates can be zeroed when enabled. Negative load/check values (speed buffs) and every other
/// stat (MalfunctionChance, ...) are left untouched, as are all non-magazine items.
/// </summary>
[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]
public class NoMagDebuffMod : IOnLoad, IOnUpdate
{
    private const int MaxAncestorDepth = 24;

    // Magazine base templates (EFT 1.3.5.1):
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
        public double? ErgoBefore;
        public double? ErgoAfter;
    }

    private sealed class PassResult
    {
        public string Label;
        public int ItemsScanned;
        public int MagazineTemplates;
        public int NewlyPatched;
        public int ChangedLoad;
        public int ChangedCheck;
        public int ChangedErgo;
        public int RemainingLoadPositive;
        public int RemainingCheckPositive;
        public int RemainingNegativeErgo;
        public int PreservedPositiveErgo;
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

            // Skip abstract Node templates (including intermediate bases such as SpringDrivenCylinder).
            if (string.Equals(item.Type, "Node", StringComparison.OrdinalIgnoreCase))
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
            var ergo = props.Ergonomics;

            var loadChanged = false;
            var checkChanged = false;
            var ergoChanged = false;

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

            if (_config.ClearNegativeErgonomics && ergo < 0)
            {
                ergoChanged = true;
                if (!_config.DryRun)
                {
                    props.Ergonomics = 0;
                }
            }

            if (loadChanged || checkChanged || ergoChanged)
            {
                res.NewlyPatched++;
                if (loadChanged) res.ChangedLoad++;
                if (checkChanged) res.ChangedCheck++;
                if (ergoChanged) res.ChangedErgo++;

                res.Changed.Add(new ChangedTemplate
                {
                    Tpl = id,
                    Name = item.Name,
                    ShortName = props.ShortName,
                    LoadBefore = load,
                    LoadAfter = loadChanged && !_config.DryRun ? 0 : load,
                    CheckBefore = check,
                    CheckAfter = checkChanged && !_config.DryRun ? 0 : check,
                    ErgoBefore = ergo,
                    ErgoAfter = ergoChanged && !_config.DryRun ? 0 : ergo
                });
            }

            var loadAfter = props.LoadUnloadModifier ?? 0;
            var checkAfter = props.CheckTimeModifier ?? 0;
            var ergoAfter = props.Ergonomics ?? 0;

            if (loadAfter > 0) res.RemainingLoadPositive++;
            if (checkAfter > 0) res.RemainingCheckPositive++;
            if (ergoAfter < 0) res.RemainingNegativeErgo++;
            if (ergoAfter > 0) res.PreservedPositiveErgo++;
            if (loadAfter < 0) res.PreservedLoadNegative++;
            if (checkAfter < 0) res.PreservedCheckNegative++;
        }

        if (!_initialPassDone)
        {
            _initialPassDone = true;
            _logger.Info(
                $"[NoMagDebuff] pass '{label}': scanned={res.ItemsScanned} magazines={res.MagazineTemplates} patched={res.NewlyPatched} (load={res.ChangedLoad} check={res.ChangedCheck} ergo={res.ChangedErgo}) remainingPositive=(load={res.RemainingLoadPositive} check={res.RemainingCheckPositive}) remainingNegativeErgo={res.RemainingNegativeErgo} preservedPositiveErgo={res.PreservedPositiveErgo} preservedNegative=(load={res.PreservedLoadNegative} check={res.PreservedCheckNegative}) dryRun={_config.DryRun}",
                null);
        }
        else if (res.NewlyPatched > 0)
        {
            _logger.Info($"[NoMagDebuff] pass '{label}': +{res.NewlyPatched} patched (load={res.ChangedLoad} check={res.ChangedCheck} ergo={res.ChangedErgo})", null);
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
                changedNegativeErgonomics = res.ChangedErgo,
                remainingPositiveLoadUnload = res.RemainingLoadPositive,
                remainingPositiveCheckTime = res.RemainingCheckPositive,
                remainingNegativeErgonomics = res.RemainingNegativeErgo,
                preservedPositiveErgonomics = res.PreservedPositiveErgo,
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
                    checkAfter = c.CheckAfter,
                    ergoBefore = c.ErgoBefore,
                    ergoAfter = c.ErgoAfter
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
/// SPT 5.0.0 does not read package.json: ModLoader looks for the single IModMetadata implementation in the
/// assembly, instantiates it with Activator.CreateInstance and validates ModGuid/Name/Author/License.
/// </summary>
public class NoMagDebuffMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.work.nomagdebuff";
    public string Name { get; init; } = "No Magazine Debuff";
    public string Author { get; init; } = "WS-CatGirl（路边一只萝莉控芙芙）<whitesocks_crs@outlook.com>";
    public List<string> Contributors { get; init; } = [];
    public SemanticVersioning.Version Version { get; init; } = SemanticVersioning.Version.Parse("0.3.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0");
    public bool HasPrepatcher { get; init; }
    public List<string> Incompatibilities { get; init; } = [];
    public Dictionary<string, SemanticVersioning.Range> ModDependencies { get; init; } = [];
    public string Url { get; init; } = "https://github.com/WS-CatGirl/SPT-NoMagDebuff";
    public string License { get; init; } = "MIT";
}
