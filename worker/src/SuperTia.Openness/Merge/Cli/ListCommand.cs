using SuperTia.Merge;
using SuperTia.Merge.Model;

namespace SuperTia.Openness.Merge;

internal sealed class ListCommand
{
    private static readonly string[] Flags = { "help", "h" };

    public int Run(CommandLine commandLine, RunContext context)
    {
        commandLine.Require(Flags, "config");
        using var session = TiaSession.Attach(context.Config?.ProjectPath, context.Log);

        context.Print("Project : " + session.ProjectPath);
        context.Print("Modified: " + (session.IsModified ? "yes (unsaved changes)" : "no"));
        context.Print();
        context.Print("PLC software             Device                        Family       Blocks Types Tables");
        foreach (var plc in Inventory.FindPlcSoftware(session))
        {
            var objects = Inventory.ListObjects(plc);
            var family = context.Config?.FamilyOf(plc.PlcName) ?? "";
            context.Print(plc.PlcName.PadRight(24) + plc.DeviceName.PadRight(30)
                + (family.Length > 0 ? family : "(unassigned)").PadRight(13)
                + objects.Count(o => o.Kind == ObjectKind.Block).ToString().PadLeft(6)
                + objects.Count(o => o.Kind == ObjectKind.Type).ToString().PadLeft(6)
                + objects.Count(o => o.Kind == ObjectKind.TagTable).ToString().PadLeft(7));
        }
        return ExitCodes.Success;
    }
}
