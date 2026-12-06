using SuperTia.Merge;
using SuperTia.Merge.Config;
using SuperTia.Merge.Service;

namespace SuperTia.Openness.Merge;

/// <summary>
/// Writes the settings of the open project from name patterns (the init command of TiaMerge). Super Tia has no
/// working directory: without --out the settings go to the project's own folder (MergeFolders), as settings.json
/// with "state" next to it.
/// </summary>
internal sealed class InitCommand
{
    private static readonly string[] Flags = { "help", "h", "force" };

    public int Run(CommandLine commandLine, RunContext context)
    {
        commandLine.Require(Flags, "config", "project", "family", "protect", "out");
        var families = commandLine.OptionList("family");
        if (families.Count == 0)
            throw new UsageException("init needs at least one --family \"<name>=<regex on the PLC software name>\".");
        var given = commandLine.Option("out");

        // The existing configuration is not read: init must also be able to replace a broken one.
        using var session = TiaSession.Attach(commandLine.Option("project"), context.Log);
        var outputPath = Path.GetFullPath(given ?? MergeFolders.SettingsFile(session.ProjectPath));
        if (File.Exists(outputPath) && !commandLine.Flag("force"))
            throw new UsageException(outputPath + " already exists; pass --force to overwrite it.");

        var config = MergeFolders.NewConfig(session.ProjectPath, TiaBuild.Major);
        foreach (var family in families)
        {
            var separator = family.IndexOf('=');
            if (separator <= 0)
                throw new UsageException("--family must look like name=regex, got '" + family + "'.");
            config.Families.Add(new FamilyConfig
            {
                Name = family.Substring(0, separator).Trim(),
                PlcNamePattern = family.Substring(separator + 1).Trim()
            });
        }
        foreach (var rule in commandLine.OptionList("protect"))
        {
            var separator = rule.IndexOf(':');
            var family = separator > 0 ? config.GetFamily(rule.Substring(0, separator).Trim()) : null;
            if (family == null)
                throw new UsageException("--protect must look like family:object and name a family given with --family, got '" + rule + "'.");
            family.Protected.Add(rule.Substring(separator + 1).Trim());
        }
        config.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        config.Save(outputPath);

        context.Print("Wrote " + outputPath);
        context.Print("Project: " + config.ProjectPath);
        context.Print();
        var plcs = Inventory.FindPlcSoftware(session);
        foreach (var family in config.Families)
        {
            var members = plcs.Where(p => config.FamilyOf(p.PlcName) == family.Name).ToList();
            context.Print("Family '" + family.Name + "': " + members.Count + " PLCs, protected: "
                + (family.Protected.Count == 0 ? "(none)" : string.Join(", ", family.Protected)));
        }
        var unassigned = plcs.Where(p => config.FamilyOf(p.PlcName).Length == 0).Select(p => p.PlcName).ToList();
        context.Print("Not in any family (" + unassigned.Count + "): "
            + (unassigned.Count == 0 ? "(none)" : string.Join(", ", unassigned)));
        return ExitCodes.Success;
    }

    /// <summary>The TIA Portal version this worker is built for: what the settings file records.</summary>
    private static int TiaVersion
    {
        get
        {
#if LEGACY_TIA_V16
            return 16;
#elif LEGACY_TIA
            return 18;
#else
            return 21;
#endif
        }
    }
}
