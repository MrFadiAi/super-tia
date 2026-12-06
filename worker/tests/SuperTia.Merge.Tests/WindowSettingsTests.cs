using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

public class WindowSettingsTests
{
    [Fact]
    public void Without_a_file_every_group_is_ticked_and_the_window_copies_PLCs()
    {
        using var dir = new TempDir();

        var settings = WindowSettings.Load(dir.Path);

        Assert.Empty(settings.UntickedFamilies);
        Assert.True(settings.IsTicked("carrousel"));
        Assert.Equal(WindowSettings.CopyKinds.Plcs, settings.CopyKind);
    }

    [Fact]
    public void What_is_saved_is_loaded_again()
    {
        using var dir = new TempDir();
        var settings = new WindowSettings { UntickedFamilies = { "carrousel" }, CopyKind = WindowSettings.CopyKinds.Hmi };

        Assert.True(settings.Save(dir.Path));

        var again = WindowSettings.Load(dir.Path);
        Assert.False(again.IsTicked("CARROUSEL"));
        Assert.True(again.IsTicked("platform"));
        Assert.Equal(WindowSettings.CopyKinds.Hmi, again.CopyKind);
    }

    [Fact]
    public void A_file_that_cannot_be_read_gives_the_defaults()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, WindowSettings.FileName), "{ this is not json");

        var settings = WindowSettings.Load(dir.Path);

        Assert.True(settings.IsTicked("carrousel"));
        Assert.Equal(WindowSettings.CopyKinds.Plcs, settings.CopyKind);
    }

    [Fact]
    public void A_folder_that_cannot_be_written_to_is_no_error()
    {
        // The "folder" is a file, so nothing can be saved in it.
        using var dir = new TempDir();
        var blocked = Path.Combine(dir.Path, "state");
        File.WriteAllText(blocked, "x");

        Assert.False(new WindowSettings().Save(blocked));
    }

    [Fact]
    public void What_is_always_left_out_from_a_plc_is_saved_and_loaded_again_whatever_the_letter_case()
    {
        using var dir = new TempDir();
        var settings = new WindowSettings();
        settings.SetLeftOutFrom("PLF-08A-PLC", new[] { "FC_MYC", "FC_STATUS_VERWERKING" });

        Assert.True(settings.Save(dir.Path));

        var again = WindowSettings.Load(dir.Path);
        Assert.Equal(new[] { "FC_MYC", "FC_STATUS_VERWERKING" }, again.LeftOutFrom("plf-08a-plc"));
        Assert.Empty(again.LeftOutFrom("PLF-01A-PLC"));
    }

    [Fact]
    public void Setting_the_objects_of_a_plc_again_replaces_them_and_nothing_removes_the_plc()
    {
        var settings = new WindowSettings();
        settings.SetLeftOutFrom("PLF-01A-PLC", new[] { "FC_MOTOR" });
        settings.SetLeftOutFrom("PLF-08A-PLC", new[] { "FC_MYC", "HOOFDPROGRAMMA" });
        settings.SetLeftOutFrom("PLF-08A-PLC", new[] { "FC_MYC" });

        Assert.Equal(new[] { "FC_MYC" }, settings.LeftOutFrom("PLF-08A-PLC"));

        settings.SetLeftOutFrom("PLF-08A-PLC", Array.Empty<string>());

        Assert.Empty(settings.LeftOutFrom("PLF-08A-PLC"));
        // The rule of another PLC stays.
        Assert.Equal(new[] { "FC_MOTOR" }, settings.LeftOutFrom("PLF-01A-PLC"));
        Assert.Equal(new[] { "PLF-01A-PLC" }, settings.AlwaysLeftOut.Keys);
    }

    [Fact]
    public void A_file_without_rules_gives_none()
    {
        // The file as versions before 0.5.0 wrote it.
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, WindowSettings.FileName), "{ \"untickedFamilies\": [\"carrousel\"], \"copyKind\": \"Plcs\" }");

        var settings = WindowSettings.Load(dir.Path);

        Assert.Empty(settings.LeftOutFrom("PLF-08A-PLC"));
        Assert.False(settings.IsTicked("carrousel"));
    }

    [Fact]
    public void A_plc_that_is_set_again_in_another_letter_case_keeps_one_entry()
    {
        var settings = new WindowSettings();
        settings.SetLeftOutFrom("PLF-08A-PLC", new[] { "FC_MYC", "HOOFDPROGRAMMA" });
        settings.SetLeftOutFrom("plf-08a-plc", new[] { "FC_MYC" });

        Assert.Single(settings.AlwaysLeftOut);
        Assert.Equal(new[] { "FC_MYC" }, settings.LeftOutFrom("PLF-08A-PLC"));

        settings.SetLeftOutFrom("Plf-08A-Plc", Array.Empty<string>());

        Assert.Empty(settings.AlwaysLeftOut);
    }

    [Fact]
    public void A_file_that_names_no_rules_as_null_gives_none_and_keeps_the_rest()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, WindowSettings.FileName),
            "{ \"untickedFamilies\": [\"carrousel\"], \"copyKind\": \"HmiTags\", \"alwaysLeftOut\": null }");

        var settings = WindowSettings.Load(dir.Path);

        Assert.Empty(settings.LeftOutFrom("PLF-08A-PLC"));
        Assert.False(settings.IsTicked("carrousel"));
        Assert.Equal(WindowSettings.CopyKinds.Hmi, settings.CopyKind);
    }

    [Fact]
    public void A_plc_with_a_null_list_gives_no_objects_until_a_rule_is_set()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, WindowSettings.FileName), "{ \"alwaysLeftOut\": { \"PLF-08A-PLC\": null } }");
        var settings = WindowSettings.Load(dir.Path);

        Assert.Empty(settings.LeftOutFrom("plf-08a-plc"));

        settings.SetLeftOutFrom("PLF-08A-PLC", new[] { "FC_MYC" });

        Assert.Equal(new[] { "FC_MYC" }, settings.LeftOutFrom("PLF-08A-PLC"));
        Assert.Single(settings.AlwaysLeftOut);
    }

    [Fact]
    public void A_plc_named_in_two_spellings_keeps_one_entry_when_a_rule_is_set()
    {
        // Only a file edited by hand names a PLC twice.
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, WindowSettings.FileName),
            "{ \"alwaysLeftOut\": { \"PLF-08A-PLC\": [\"FC_A\", \"FC_D\"], \"plf-08a-plc\": [\"FC_B\"] } }");
        var settings = WindowSettings.Load(dir.Path);

        settings.SetLeftOutFrom("PLF-08A-PLC", new[] { "FC_C" });

        Assert.Single(settings.AlwaysLeftOut);
        Assert.Equal(new[] { "FC_C" }, settings.LeftOutFrom("plf-08a-plc"));

        settings.SetLeftOutFrom("Plf-08A-Plc", Array.Empty<string>());

        Assert.Empty(settings.AlwaysLeftOut);
    }

    [Fact]
    public void The_file_is_the_one_of_the_design()
    {
        // Written as the design names it (section 4): the window of another version and the test driver read it too.
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, WindowSettings.FileName);
        File.WriteAllText(file, "{ \"untickedFamilies\": [], \"copyKind\": \"Plcs\", \"alwaysLeftOut\": { \"PLF-08A-PLC\": [\"FC_COMM_MYC_CHR\", \"FC_STATUS_VERWERKING\"] } }");

        var settings = WindowSettings.Load(dir.Path);
        Assert.Equal(new[] { "FC_COMM_MYC_CHR", "FC_STATUS_VERWERKING" }, settings.LeftOutFrom("PLF-08A-PLC"));

        // Written back with the same names.
        Assert.True(settings.Save(dir.Path));
        var written = File.ReadAllText(file);
        Assert.Contains("\"alwaysLeftOut\"", written);
        Assert.Contains("\"PLF-08A-PLC\"", written);
        Assert.Contains("\"FC_COMM_MYC_CHR\"", written);
        Assert.Contains("\"FC_STATUS_VERWERKING\"", written);
    }

    [Fact]
    public void The_project_whose_second_step_is_still_to_do_is_kept()
    {
        using var dir = new TempDir();

        Assert.True(new WindowSettings { OwnValuesStepOf = "PACKER.ap18" }.Save(dir.Path));

        Assert.Equal("PACKER.ap18", WindowSettings.Load(dir.Path).OwnValuesStepOf);
        // A file of a version before the settings screen has no such line.
        File.WriteAllText(Path.Combine(dir.Path, WindowSettings.FileName), "{ \"untickedFamilies\": [\"carrousel\"], \"ownValuesStepOf\": null }");
        Assert.Equal("", WindowSettings.Load(dir.Path).OwnValuesStepOf);
    }
}
