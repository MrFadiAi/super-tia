using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Siemens.Engineering;
using Siemens.Engineering.Download;
using Siemens.Engineering.SW;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>
/// PLC download via the Openness <see cref="DownloadProvider"/> (verified present on the
/// real V16/V18 PublicAPI DLLs and the V21 split DLLs). confirm=false is a READ-ONLY
/// readiness preview (provider + connection config + block consistency + PG/PC routes);
/// confirm=true performs the download, answering TIA's pre/post prompts from
/// <see cref="DownloadPromptPolicy"/> (each answered prompt is logged into the result).
/// The Download(IConfiguration, pre, post, options) call is invoked via reflection because
/// its parameter types are not on every worker's compile-time reference. Route selection
/// (Modes → PcInterfaces → TargetInterfaces, ranked by /24 subnet proximity to the CPU)
/// and the prompt-answer table are adapted from the MIT-licensed
/// TIA_Portal_Openness_MCP (bulaofen0036-coder) Portal.Download.cs.
/// </summary>
public static class PlcDownloadService
{
    public static PlcDownloadResultInfo Preview(Project project, string? plcName)
        => Run(project, plcName, confirm: false, options: new DownloadPromptOptions(), password: null, pgPcInterface: null, autoCompile: true, valueProtect: false);

    public static PlcDownloadResultInfo Download(Project project, string? plcName, bool confirm, DownloadPromptOptions options, string? password, string? pgPcInterface = null, bool autoCompile = true, bool valueProtect = true)
        => Run(project, plcName, confirm, options, password, pgPcInterface, autoCompile, valueProtect);

    private static PlcDownloadResultInfo Run(
        Project project, string? plcName, bool confirm, DownloadPromptOptions options, string? password, string? pgPcInterface, bool autoCompile, bool valueProtect)
    {
        // Resolve the OWNING DEVICE with the software (S7-1200s expose the download
        // provider on their device items, so the device is needed for provider resolution).
        var (device, plcSoftware) = PlcSoftwareFinder.ResolveUnique(project, plcName);
        var result = new PlcDownloadResultInfo
        {
            PlcName = plcSoftware.Name,
            Mode = confirm ? "apply" : "preview",
        };

        Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': resolving DownloadProvider...");
        var provider = ResolveProvider(plcSoftware, device);
        Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': provider={(provider is not null ? "found" : "NOT available")}");
        result.HasDownloadProvider = provider is not null;
        if (provider is null)
        {
            result.Ok = false;
            result.Message = "DownloadProvider service not available for this PLC. Ensure the hardware configuration has network settings.";
            return result;
        }

        object? configuration = null;
        try { configuration = provider!.Configuration; } catch (EngineeringException ex) { result.Message = ex.Message; }
        result.HasConfiguration = configuration is not null;
        if (configuration is null)
        {
            result.Ok = false;
            result.Message = "No connection configuration found. Configure the PLC's PROFINET/IP address in the hardware configuration first.";
            return result;
        }

        // Consistency gate: downloading an inconsistent program asks questions best answered
        // by compiling first — surface the stale blocks, keeping the OBJECTS so the apply
        // path can auto-compile exactly them (block-scoped, seconds each).
        Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': checking consistency...");
        var stale = CollectStale(plcSoftware);
        var staleNames = stale.Select(x => x.Name).ToList();
        Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': {stale.Count} stale block(s)/type(s)");
        result.IsConsistent = stale.Count == 0;
        if (stale.Count > 0)
        {
            result.StaleBlocks = staleNames;
        }

        // Read-only route list (best-first) — a multi-NIC PC can be diagnosed before any CPU is touched.
        var routes = EnumerateRoutes(configuration);
        result.Routes = routes
            .OrderByDescending(r => r.Score)
            .Select(r => r.Describe())
            .ToList();
        result.RouteInterfaces = routes
            .Select(r => r.PcInterfaceName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!confirm)
        {
            result.Ok = result.HasDownloadProvider && result.HasConfiguration && result.IsConsistent;
            var issues = new List<string>();
            if (!string.IsNullOrWhiteSpace(pgPcInterface)
                && routes.Count > 0
                && routes.All(r => r.PcInterfaceName.IndexOf(pgPcInterface!, StringComparison.OrdinalIgnoreCase) < 0))
            {
                var available = string.Join(" | ", routes.Select(r => r.PcInterfaceName).Distinct());
                issues.Add($"no PG/PC interface matches '{pgPcInterface}' (available: {available})");
            }
            if (!result.IsConsistent)
            {
                issues.Add($"{staleNames.Count} block(s)/type(s) not compiled: {string.Join(", ", staleNames.Take(10))}"
                           + (staleNames.Count > 10 ? ", …" : "")
                           + (autoCompile ? " — will be auto-compiled before the download" : " — run compile_check first (autoCompile off)"));
            }
            if (routes.Count == 0)
            {
                issues.Add("no PG/PC route enumerated for this configuration");
            }

            // Planned route (the SAME filter+ranking apply mode uses, but NOT applied) so the
            // user can verify adapter AND target before anything reaches a CPU.
            result.Route = routes.Count == 0 ? null : "(planned) " + PlanRoute(routes, pgPcInterface)!.Describe();

            result.Message = issues.Count == 0
                ? $"PLC '{result.PlcName}' ready for download ({routes.Count} route(s)). Route: {result.Route}"
                : $"PLC '{result.PlcName}' has {issues.Count} readiness issue(s): {string.Join("; ", issues)}";
            return result;
        }

        if (!result.IsConsistent && options.ConsistentBlocksOnly)
        {
            if (!autoCompile)
            {
                result.Ok = false;
                result.Message = $"{stale.Count} block(s)/type(s) are not compiled — download refused (autoCompile off). Compile first via compile_check.";
                return result;
            }

            // Auto-compile exactly the stale objects — the TIA "compile changes" equivalent,
            // block-scoped (seconds each). A failing compile aborts BEFORE any CPU is
            // touched, with the compiler errors named.
            var compiled = new List<string>();
            foreach (var item in stale)
            {
                Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': auto-compiling {item.Name}...");
                var compileResult = CompileChecker.CompileObject(item.Target);
                if (compileResult.ErrorCount > 0)
                {
                    result.Ok = false;
                    result.Message = "auto-compile failed, download NOT started: "
                                    + ConsistencyText.CompileFailureMessage(item.Name, compileResult.ErrorCount, compileResult.WarningCount, CompileChecker.ErrorTexts(compileResult));
                    result.CompiledBlocks = compiled;
                    return result;
                }
                compiled.Add(item.Name);
            }
            result.CompiledBlocks = compiled;
            result.IsConsistent = true;
            if (compiled.Count > 0)
            {
                Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': auto-compiled {compiled.Count} item(s)");
            }
        }

        // ---- apply ----
        // VALUE PROTECT (default): the Openness download reinitializes DBs (no keep-values
        // knob exists); snapshot the global DBs over S7 BEFORE the transfer and write the
        // bytes back AFTER — the caller's values survive a full-program download. The
        // restore runs in finally so values are written back even when the download fails
        // (values are orthogonal to code state).
        var valueReport = new PlcValueProtector.Report();
        var valueSnapshots = valueProtect
            ? PlcValueProtector.Snapshot(device, plcSoftware, valueReport)
            : new List<PlcValueProtector.DbSnapshot>();

        // CHANGED-ONLY (scope "changed", the default) and SHIELD (scope "shield"):
        // export the UNCHANGED global DBs, delete them offline (out of the download
        // scope), download, re-import in finally. "Unchanged" = no code/interface/
        // creation timestamp newer than the last download THIS tool performed (per-PLC
        // marker, persisted) — DBs the user edited since stay in scope and reinitialize,
        // exactly the requested changed-only semantics. scope "shield" shields ALL global
        // DBs regardless; first baseline (no marker) shields none.
        List<PlcDbShield.ShieldedDb> shieldedDbs;
        PlcDbShield.ShieldReport? shield;
        var projectName = project.Name;
        if (options.IsShieldScope || options.IsDeltaScope)
        {
            var marker = DownloadMarker.Get(projectName, result.PlcName);
            Func<Siemens.Engineering.SW.Blocks.GlobalDB, bool>? unchanged = null;
            if (options.IsDeltaScope && marker is not null)
            {
                var stamp = marker.Value;
                unchanged = db =>
                {
                    try
                    {
                        return db.CodeModifiedDate <= stamp
                               && db.InterfaceModifiedDate <= stamp
                               && db.CreationDate <= stamp
                               && db.IsConsistent;
                    }
                    catch (EngineeringException)
                    {
                        return false; // unreadable state — keep it in scope
                    }
                };
            }
            Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': changed-only shield (marker={(marker?.ToString("yyyy-MM-dd HH:mm:ss")) ?? "none — baseline"})");
            shield = PlcDbShield.Shield(plcSoftware, out shieldedDbs, unchanged);
        }
        else
        {
            shield = null;
            shieldedDbs = new List<PlcDbShield.ShieldedDb>();
        }
        try
        {
            // Shield/changed-only deliberately breaks offline consistency (DBs are gone) —
            // the download MUST take the all-blocks route and never tries to recompile.
            if (options.IsShieldScope || options.IsDeltaScope)
            {
                options.ConsistentBlocksOnly = false;
            }

            // CPUs with an access password ask for it during the download (the unhandled
            // 'ModuleWriteAccessPassword' configuration). Subscribe the legitimation handler
            // BEFORE Download() so the password is already available when TIA asks.
            using var passwordScope = AttachPasswordHandler(configuration, password, out var handlerStatus);
            result.PasswordHandler = handlerStatus;
            var prompts = new List<PlcDownloadPromptInfo>();
            DownloadConfigurationDelegate pre = config => AnswerPrompt(config, options, password, "pre", prompts);
            DownloadConfigurationDelegate post = config => AnswerPrompt(config, options, password, "post", prompts);
            result.Prompts = prompts;

            var route = SelectRoute(configuration, pgPcInterface, out var routeError);
            if (routeError is not null)
            {
                result.Ok = false;
                result.Message = routeError;
                return result;
            }
            result.Route = route?.Describe() ?? "(no route selected — raw connection configuration)";

            var downloadMethod = provider!.GetType()
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "Download"
                    && m.GetParameters().Length == 4
                    && m.GetParameters()[1].ParameterType.Name == "DownloadConfigurationDelegate");
            if (downloadMethod is null)
            {
                result.Ok = false;
                result.Message = "Download(IConfiguration,…) method not found on DownloadProvider — TIA Portal version mismatch?";
                return result;
            }

            var downloadConfig = route?.Target ?? configuration!;
            var rawResult = downloadMethod.Invoke(provider, new[] { downloadConfig, pre, post, DownloadOptions.Software });
            if (rawResult is not DownloadResult downloadResult)
            {
                result.Ok = false;
                result.Message = "Download returned an unexpected result type.";
                return result;
            }

            result.Ok = downloadResult.State is DownloadResultState.Success
                        or DownloadResultState.Information
                        or DownloadResultState.Warning;
            result.State = downloadResult.State.ToString();
            result.ErrorCount = downloadResult.ErrorCount;
            result.WarningCount = downloadResult.WarningCount;
            result.Errors = CollectMessages(downloadResult.Messages, "Error");
            result.Warnings = CollectMessages(downloadResult.Messages, "Warning");
            result.Message = $"Download {downloadResult.State}: {downloadResult.ErrorCount} error(s), {downloadResult.WarningCount} warning(s). Route: {result.Route}";
            return result;
        }
        catch (DownloadAbortException ex)
        {
            result.Ok = false;
            result.Message = "Download ABORTED before transfer — nothing was changed on the CPU: " + ex.Message + RouteSuffix(result);
            return result;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is DownloadAbortException abort)
        {
            result.Ok = false;
            result.Message = "Download ABORTED before transfer — nothing was changed on the CPU: " + abort.Message + RouteSuffix(result);
            return result;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            result.Ok = false;
            result.Message = "Download failed: " + FullMessage(ex.InnerException) + RouteSuffix(result) + HandlerSuffix(result) + PasswordHint(result);
            return result;
        }
        catch (Exception ex)
        {
            result.Ok = false;
            result.Message = "Download failed: " + FullMessage(ex) + RouteSuffix(result) + HandlerSuffix(result) + PasswordHint(result);
            return result;
        }
        finally
        {
            // VALUE PROTECT restore — runs on EVERY exit path (success, failure, abort):
            // values are orthogonal to code state, so they go back regardless.
            if (valueProtect && valueSnapshots.Count > 0)
            {
                Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': restoring {valueSnapshots.Count} DB value snapshot(s)...");
                PlcValueProtector.Restore(device, valueSnapshots, valueReport);
                result.ValuesProtected = valueReport.Protected;
                result.ValuesRestored = valueReport.Restored;
                result.ValueNotes = string.Join("; ", valueReport.Skipped.Concat(
                    valueReport.Error is null ? Array.Empty<string>() : new[] { valueReport.Error }));
                Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': value protect {valueReport.Restored}/{valueReport.Protected} DB(s)"
                                        + (string.IsNullOrEmpty(result.ValueNotes) ? "" : " — notes: " + result.ValueNotes));
                result.Message += $" [value protect via {valueReport.Ip}: {valueReport.Restored}/{valueReport.Protected} DBs restored]";
            }
            else if (valueProtect)
            {
                // Snapshot produced NOTHING — a connect-level error OR every DB skipped
                // (the S7-1200 block-info failure mode that once passed silently). Always
                // loud: the user must know the download ran UNPROTECTED.
                var reason = valueReport.Error ?? (valueReport.Skipped.Count > 0
                    ? "no DB could be read: " + string.Join("; ", valueReport.Skipped.Take(3))
                    : "no global DBs found");
                result.ValuesProtected = 0;
                result.ValuesRestored = 0;
                result.ValueNotes = reason;
                result.Message += $" [value protect UNAVAILABLE: {reason}]";
                Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': VALUE PROTECT UNAVAILABLE — {reason}");
            }

            // SHIELD MODE restore — runs on EVERY exit path: the offline project must never
            // be left with its DBs deleted.
            if (shield is not null)
            {
                PlcDbShield.Unshield(shieldedDbs, shield);
                result.ShieldedDbs = shield.Shielded;
                result.ShieldRestored = shield.Reimported;
                result.ShieldNotes = string.Join("; ",
                    shield.FailedToExport.Concat(shield.FailedToReimport));
                Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': shield restored {shield.Reimported}/{shield.Shielded} DB(s)"
                                        + (string.IsNullOrEmpty(result.ShieldNotes) ? "" : " — issues: " + result.ShieldNotes));
            }

            // Record the download marker ONLY on success — the next changed-only download
            // trusts everything older than this moment to be online-identical.
            if (result.Ok && !string.IsNullOrEmpty(projectName))
            {
                DownloadMarker.Set(projectName!, result.PlcName);
                Console.Error.WriteLine($"[DOWNLOAD] '{result.PlcName}': download marker updated");
            }
        }
    }

    /// <summary>Raised inside a download prompt delegate to abort the download BEFORE the
    /// transfer — the fail-safe path for keep-actual-values (never guess enum semantics
    /// when the user's DB values are at stake).</summary>
    private sealed class DownloadAbortException : Exception
    {
        public DownloadAbortException(string message) : base(message) { }
    }

    /// <summary>When a password prompt went unanswered, say WHAT to do — the raw TIA error
    /// ("configuration … was unhandled") never names the missing password.</summary>
    private static string PasswordHint(PlcDownloadResultInfo result)
        => result.Prompts.Any(p => p.Type.IndexOf("Password", StringComparison.OrdinalIgnoreCase) >= 0
                                    && p.Answer.StartsWith("(unanswered", StringComparison.Ordinal))
            ? " — the CPU requires an access password: enter it in the Password field and retry"
            : "";

    /// <summary>EngineeringException messages carry the real reason after the generic
    /// "'Download' of type ..." prefix, often after a blank line — return the message whole,
    /// with nested exception texts appended, so nothing hides behind UI truncation.</summary>
    private static string FullMessage(Exception ex)
    {
        var text = ex.Message;
        var inner = ex.InnerException;
        var depth = 0;
        while (inner is not null && depth < 3)
        {
            text += " | " + inner.Message;
            inner = inner.InnerException;
            depth++;
        }
        return text;
    }

    private static string RouteSuffix(PlcDownloadResultInfo result)
        => string.IsNullOrEmpty(result.Route) ? "" : $" [route: {result.Route}]";

    private static string HandlerSuffix(PlcDownloadResultInfo result)
        => string.IsNullOrEmpty(result.PasswordHandler) || result.PasswordHandler == "attached"
            ? ""
            : $" [password handler: {result.PasswordHandler}]";

    private static DownloadProvider? ResolveProvider(PlcSoftware plcSoftware, Siemens.Engineering.HW.Device device)
    {
        var direct = TryGetService<DownloadProvider>(plcSoftware);
        if (direct is not null) return direct;

        // S7-1200 CPUs in nested device groups (exactly the carousel CPUs in this plant)
        // expose the Online/Download providers ONLY on their device items — never on the
        // PlcSoftware. Walk ALL items of the OWNING device (CPU item, PROFINET interface
        // items, nested submodules). Deliberately no SoftwareContainer.Software matching:
        // Openness hands out a DISTINCT wrapper instance per call, so reference equality
        // never hits (the bug that made every PLC report provider-unavailable).
        return FindProviderInItems(device.DeviceItems);
    }

    private static DownloadProvider? FindProviderInItems(Siemens.Engineering.HW.DeviceItemComposition items)
    {
        foreach (var item in items)
        {
            var service = TryGetService<DownloadProvider>(item);
            if (service is not null) return service;

            var child = FindProviderInItems(item.DeviceItems);
            if (child is not null) return child;
        }
        return null;
    }

    private static T? TryGetService<T>(Siemens.Engineering.IEngineeringServiceProvider provider)
        where T : class, Siemens.Engineering.IEngineeringService
    {
        try { return provider.GetService<T>(); }
        catch (EngineeringException) { return null; }
    }

    private sealed class StaleItem
    {
        public string Name = "";
        public object Target = null!;
    }

    private static List<StaleItem> CollectStale(PlcSoftware plcSoftware)
    {
        var stale = new List<StaleItem>();
        WalkStaleBlocks(plcSoftware.BlockGroup, stale);
        WalkStaleTypes(plcSoftware.TypeGroup, stale);
        return stale;
    }

    private static void WalkStaleBlocks(Siemens.Engineering.SW.Blocks.PlcBlockGroup group, List<StaleItem> stale)
    {
        foreach (var block in group.Blocks)
        {
            try
            {
                if (!block.IsConsistent) stale.Add(new StaleItem { Name = block.Name, Target = block });
            }
            catch (EngineeringException) { stale.Add(new StaleItem { Name = block.Name + " (unreadable)", Target = block }); }
        }
        foreach (var child in group.Groups)
        {
            WalkStaleBlocks(child, stale);
        }
    }

    private static void WalkStaleTypes(Siemens.Engineering.SW.Types.PlcTypeGroup group, List<StaleItem> stale)
    {
        foreach (var type in group.Types)
        {
            try
            {
                if (!type.IsConsistent) stale.Add(new StaleItem { Name = type.Name + " (type)", Target = type });
            }
            catch (EngineeringException) { stale.Add(new StaleItem { Name = type.Name + " (type, unreadable)", Target = type }); }
        }
        foreach (var child in group.Groups)
        {
            WalkStaleTypes(child, stale);
        }
    }

    // ---- prompt answering ---------------------------------------------------------------

    private static void AnswerPrompt(object config, DownloadPromptOptions options, string? password, string phase, List<PlcDownloadPromptInfo> log)
    {
        var typeName = config.GetType().Name;

        // Password prompts (ModuleWriteAccessPassword, …) are NOT Yes/No questions — the
        // documented answer (Siemens Openness manual download example, and probed on the real
        // V18 DLL): cast the config and call SetPassword(SecureString), declared PUBLIC on the
        // PRIVATE base class DownloadPasswordConfiguration (a declaringType-filtered probe
        // misses it — that misread is what kept this prompt 'unhandled'). The connection's
        // OnlineLegitimation handler stays armed as belt-and-braces.
        if (typeName.IndexOf("Password", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            var entry = new PlcDownloadPromptInfo
            {
                Phase = phase,
                Type = typeName,
            };
            if (string.IsNullOrEmpty(password))
            {
                entry.Answer = "(unanswered — no password set)";
                entry.Why = "the CPU requires an access password — fill the Password field and retry";
            }
            else
            {
                entry.Applied = TrySetPassword(config, password!);
                entry.Answer = entry.Applied ? "(password set)" : "(SetPassword not found — FAILED)";
                entry.Why = "SetPassword(SecureString) on the config (manual's cast pattern)";
            }
            lock (log) log.Add(entry);
            return;
        }

        var decision = DownloadPromptPolicy.Decide(typeName, options);
        if (decision.AbortRequested)
        {
            var abortEntry = new PlcDownloadPromptInfo
            {
                Phase = phase,
                Type = typeName,
                Answer = "(download aborted)",
                Why = decision.Why,
            };
            lock (log) log.Add(abortEntry);
            throw new DownloadAbortException(decision.Why);
        }

        bool applied = false;
        if (decision.Selection != null)
        {
            applied = SetSelection(config, decision.Selection);
            // FAIL-SAFE for the values-critical selection: if KeepActualValues cannot be
            // applied on THIS TIA version (enum member differs), abort rather than let the
            // download continue on TIA's default — which reinitialized live DBs once.
            if (!applied
                && decision.Selection.IndexOf("KeepActualValues", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var entry = new PlcDownloadPromptInfo
                {
                    Phase = phase,
                    Type = typeName,
                    Answer = $"(selection '{decision.Selection}' not applicable — download aborted)",
                    Why = "could not apply KeepActualValues on this TIA version; aborting rather than risk reinitialization",
                };
                lock (log) log.Add(entry);
                throw new DownloadAbortException(entry.Why);
            }
        }
        else if (decision.Checked != null)
        {
            applied = SetChecked(config, decision.Checked.Value);
        }

        string message = "";
        try { message = config.GetType().GetProperty("Message")?.GetValue(config) as string ?? ""; }
        catch { /* informational prompts may not carry one */ }

        lock (log)
        {
            log.Add(new PlcDownloadPromptInfo
            {
                Phase = phase,
                Type = typeName,
                Message = message,
                Answer = decision.Selection ?? (decision.Checked.HasValue ? (decision.Checked.Value ? "Checked" : "Unchecked") : "(unanswered)"),
                Applied = applied,
                Why = decision.Why,
            });
        }
    }

    /// <summary>Set the password on a download configuration: SetPassword(SecureString) —
    /// declared public on the PRIVATE base DownloadPasswordConfiguration, so GetMethods()
    /// (which includes inherited public methods) finds it while a declaringType-filtered
    /// probe does not. Falls back to a settable Password property.</summary>
    private static bool TrySetPassword(object config, string password)
    {
        var secure = new System.Security.SecureString();
        foreach (var c in password) secure.AppendChar(c);
        secure.MakeReadOnly();

        try
        {
            var method = config.GetType()
                .GetMethods()
                .FirstOrDefault(m => m.Name == "SetPassword" && m.GetParameters().Length == 1);
            if (method is not null)
            {
                var paramType = method.GetParameters()[0].ParameterType;
                object arg = paramType == typeof(System.Security.SecureString)
                    ? secure
                    : (object)password;
                method.Invoke(config, new[] { arg });
                return true;
            }

            var prop = config.GetType().GetProperties().FirstOrDefault(p =>
                p.Name.IndexOf("Password", StringComparison.OrdinalIgnoreCase) >= 0 && p.CanWrite);
            if (prop is not null)
            {
                prop.SetValue(config, prop.PropertyType == typeof(System.Security.SecureString) ? secure : password);
                return true;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[DOWNLOAD] TrySetPassword failed: {ex.Message}");
            return false;
        }
        return false;
    }

    /// <summary>Answer the connection's OnlineLegitimation prompts with the CPU password —
    /// THE answer channel for ModuleWriteAccessPassword (the download-delegate config itself
    /// has nothing settable; without this handler TIA aborts with "…was unhandled").
    /// Subscription via reflection + an expression-built delegate matching the ACTUAL
    /// signature — OnlineConfigurationDelegate takes ONE parameter (OnlineConfiguration);
    /// a CreateDelegate on a (sender, config) method silently mismatches and never attaches
    /// (the exact bug that kept failing live). V16's ConnectionConfiguration has no such
    /// event — a missing event is a clean no-op there.</summary>
    private static IDisposable? AttachPasswordHandler(object configuration, string? password, out string status)
    {
        if (string.IsNullOrEmpty(password))
        {
            status = "no password provided";
            return null;
        }

        var evt = configuration.GetType().GetEvent("OnlineLegitimation");
        if (evt is null || evt.EventHandlerType is null)
        {
            status = "no OnlineLegitimation event on the configuration type " + configuration.GetType().Name;
            return null;
        }

        try
        {
            var secure = new System.Security.SecureString();
            foreach (var c in password!) secure.AppendChar(c);
            secure.MakeReadOnly();

            var handleMethod = typeof(PlcDownloadService)
                .GetMethod(nameof(HandleOnlineLegitimation), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            if (handleMethod is null)
            {
                status = "internal: handler method not found";
                return null;
            }

            // (OnlineConfiguration cfg) => HandleOnlineLegitimation((object)cfg)
            var invoke = evt.EventHandlerType.GetMethod("Invoke")!;
            var delegateParams = invoke.GetParameters();
            var cfgParam = System.Linq.Expressions.Expression.Parameter(delegateParams[0].ParameterType, "cfg");
            var body = System.Linq.Expressions.Expression.Call(
                handleMethod,
                System.Linq.Expressions.Expression.Convert(cfgParam, typeof(object)));
            var handler = System.Linq.Expressions.Expression
                .Lambda(evt.EventHandlerType, body, cfgParam)
                .Compile();

            evt.AddEventHandler(configuration, handler);
            PasswordScope.Configure(secure);
            Console.Error.WriteLine("[DOWNLOAD] OnlineLegitimation handler ATTACHED on " + configuration.GetType().Name);
            status = "attached";
            return new HandlerScope(() =>
            {
                try { evt.RemoveEventHandler(configuration, handler); } catch { /* disposing */ }
            });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[DOWNLOAD] OnlineLegitimation attach FAILED: {ex.Message}");
            status = "attach failed: " + ex.Message;
            return null;
        }
    }

    private static void HandleOnlineLegitimation(object config)
    {
        var name = config.GetType().Name;
        Console.Error.WriteLine($"[DOWNLOAD] OnlineLegitimation FIRED: {name}");
        if (name.IndexOf("Password", StringComparison.OrdinalIgnoreCase) < 0) return;
        var secure = PasswordScope.Current;
        if (secure is null)
        {
            Console.Error.WriteLine("[DOWNLOAD] legitimation asked for a password but none is armed");
            return;
        }

        try
        {
            // OnlinePasswordConfiguration.SetPassword(SecureString) — verified present on
            // the real V16 + V18 PublicAPI DLLs.
            config.GetType()
                .GetMethods()
                .FirstOrDefault(m => m.Name == "SetPassword" && m.GetParameters().Length == 1)
                ?.Invoke(config, new object[] { secure });
            Console.Error.WriteLine($"[DOWNLOAD] legitimation: SetPassword applied on {name}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[DOWNLOAD] legitimation SetPassword failed: {ex.Message}");
        }
    }

    private static class PasswordScope
    {
        private static System.Security.SecureString? _current;
        public static void Configure(System.Security.SecureString secure) => _current = secure;
        public static System.Security.SecureString? Current => _current;
    }

    private sealed class HandlerScope : IDisposable
    {
        private Action? _detach;
        public HandlerScope(Action detach) { _detach = detach; }
        public void Dispose() { _detach?.Invoke(); _detach = null; }
    }

    private static bool SetSelection(object config, string selectionName)
    {
        try
        {
            var prop = config.GetType().GetProperty("CurrentSelection");
            if (prop?.PropertyType.IsEnum != true) return false;
            if (!Enum.GetNames(prop.PropertyType).Any(n => string.Equals(n, selectionName, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
            prop.SetValue(config, Enum.Parse(prop.PropertyType, selectionName, ignoreCase: true));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool SetChecked(object config, bool value)
    {
        try
        {
            var prop = config.GetType().GetProperty("Checked");
            if (prop is null) return false;
            prop.SetValue(config, value);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static List<string> CollectMessages(IEnumerable? messages, string severity)
    {
        var collected = new List<string>();
        Collect(messages, severity, collected);
        return collected;
    }

    private static void Collect(IEnumerable? messages, string severity, List<string> into)
    {
        if (messages is null) return;
        foreach (var obj in messages)
        {
            if (obj is null) continue;
            try
            {
                var text = obj.GetType().GetProperty("Message")?.GetValue(obj) as string ?? string.Empty;
                var stateName = obj.GetType().GetProperty("State")?.GetValue(obj)?.ToString() ?? string.Empty;
                if (stateName == severity && !string.IsNullOrWhiteSpace(text))
                {
                    into.Add(text);
                }
                if (obj.GetType().GetProperty("Messages")?.GetValue(obj) is IEnumerable nested)
                {
                    Collect(nested, severity, into);
                }
            }
            catch { /* best effort */ }
        }
    }

    // ---- PG/PC route selection (reflection over Modes -> PcInterfaces -> TargetInterfaces) ----

    private sealed class DownloadRoute
    {
        public object Target = null!;
        public string ModeName = string.Empty;
        public string PcInterfaceName = string.Empty;
        public List<string> PcAddresses = new();
        public string TargetName = string.Empty;
        public List<string> TargetAddresses = new();
        public int Score;

        public string Describe() =>
            $"{ModeName} / {PcInterfaceName}"
            + (PcAddresses.Count > 0 ? $" [{string.Join(", ", PcAddresses)}]" : " [no IP]")
            + $" -> {TargetName}"
            + (TargetAddresses.Count > 0 ? $" [{string.Join(", ", TargetAddresses)}]" : string.Empty);
    }

    private static List<DownloadRoute> EnumerateRoutes(object connectionConfiguration)
    {
        var routes = new List<DownloadRoute>();
        foreach (var mode in EnumerateProperty(connectionConfiguration, "Modes"))
        {
            foreach (var pcInterface in EnumerateProperty(mode, "PcInterfaces"))
            {
                foreach (var target in EnumerateProperty(pcInterface, "TargetInterfaces"))
                {
                    if (target is null) continue;
                    var route = new DownloadRoute
                    {
                        Target = target,
                        ModeName = ReadString(mode, "Name"),
                        PcInterfaceName = ReadString(pcInterface, "Name"),
                        PcAddresses = ReadAddresses(pcInterface),
                        TargetName = ReadString(target, "Name"),
                        TargetAddresses = ReadAddresses(target),
                    };
                    route.Score = DownloadRouteScoring.ScoreRoute(route.PcAddresses, route.TargetAddresses);
                    routes.Add(route);
                }
            }
        }
        return routes;
    }

    /// <summary>Filter by interface then rank — the choice BOTH preview (planned route) and
    /// apply use, so what the user verified is what the download does.</summary>
    private static List<DownloadRoute> FilterAndRank(List<DownloadRoute> candidates, string? pgPcInterface)
    {
        if (!string.IsNullOrWhiteSpace(pgPcInterface))
        {
            // The plant is often reachable ONLY via one adapter (e.g. a TAP/VPN adapter whose
            // subnet shares nothing with the PLC subnet — automatic ranking cannot know).
            candidates = candidates
                .Where(r => r.PcInterfaceName.IndexOf(pgPcInterface!, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
        }

        return candidates
            .OrderByDescending(r => r.Score) // stable: TIA's enumeration order breaks ties
            .ToList();
    }

    private static DownloadRoute? PlanRoute(List<DownloadRoute> routes, string? pgPcInterface)
    {
        var ranked = FilterAndRank(routes, pgPcInterface);
        return ranked.Count == 0 ? null : ranked[0];
    }

    private static DownloadRoute? SelectRoute(object connectionConfiguration, string? pgPcInterface, out string? error)
    {
        error = null;
        var candidates = EnumerateRoutes(connectionConfiguration);
        if (!string.IsNullOrWhiteSpace(pgPcInterface) && candidates.Count > 0)
        {
            var anyMatch = candidates.Any(r => r.PcInterfaceName.IndexOf(pgPcInterface!, StringComparison.OrdinalIgnoreCase) >= 0);
            if (!anyMatch)
            {
                var available = string.Join(" | ", candidates.Select(r => r.PcInterfaceName).Distinct());
                error = $"No PG/PC interface matches '{pgPcInterface}'. Available: {available}";
                return null;
            }
        }

        var ranked = FilterAndRank(candidates, pgPcInterface);
        if (ranked.Count == 0) return null;

        var applyMethod = connectionConfiguration.GetType()
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "ApplyConfiguration"
                && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType.Name == "ConfigurationTargetInterface");

        foreach (var route in ranked)
        {
            try
            {
                if (applyMethod?.Invoke(connectionConfiguration, new[] { route.Target }) is bool ok && ok)
                {
                    return route;
                }
            }
            catch { /* try next */ }
        }
        return ranked[0];
    }

    private static List<object?> EnumerateProperty(object? owner, string propertyName)
    {
        var items = new List<object?>();
        try
        {
            if (owner?.GetType().GetProperty(propertyName)?.GetValue(owner) is IEnumerable enumerable)
            {
                foreach (var item in enumerable) items.Add(item);
            }
        }
        catch { /* best effort */ }
        return items;
    }

    private static string ReadString(object? owner, string propertyName)
    {
        try { return owner?.GetType().GetProperty(propertyName)?.GetValue(owner)?.ToString() ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static List<string> ReadAddresses(object? owner)
    {
        var addresses = new List<string>();
        foreach (var address in EnumerateProperty(owner, "Addresses"))
        {
            var value = ReadString(address, "Address");
            if (!string.IsNullOrWhiteSpace(value)) addresses.Add(value);
        }
        return addresses;
    }
}
