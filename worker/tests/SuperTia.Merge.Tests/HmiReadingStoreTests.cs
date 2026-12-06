using SuperTia.Merge.Hmi;

namespace SuperTia.Merge.Tests;

public class HmiReadingStoreTests
{
    [Fact]
    public void A_reading_folder_is_named_after_the_time_and_lies_under_hmi_readings()
    {
        using var dir = new TempDir();

        var folder = HmiReadingStore.NewFolder(dir.Path);

        Assert.StartsWith(Path.Combine(dir.Path, "hmi-readings"), folder);
        Assert.Matches(@"\d{8}-\d{6}-\d{3}$", Path.GetFileName(folder));
        HmiTestData.Project().Save(folder);
        var newest = HmiReadingStore.Newest(dir.Path);
        Assert.NotNull(newest);
        Assert.Equal(4, newest!.Hmis.Count);
        Assert.Equal(folder, newest.Dir);
    }

    [Fact]
    public void The_newest_reading_is_found_and_none_when_there_is_none()
    {
        using var dir = new TempDir();
        Assert.Null(HmiReadingStore.Newest(dir.Path));

        HmiTestData.Project().Save(Path.Combine(HmiReadingStore.Root(dir.Path), "20261126-100000-000"));
        HmiTestData.Project().Save(Path.Combine(HmiReadingStore.Root(dir.Path), "20261127-090000-000"));
        // A folder that is no reading, and one that is not named by TiaMerge, are skipped.
        Directory.CreateDirectory(Path.Combine(HmiReadingStore.Root(dir.Path), "20261127-093000-000"));
        Directory.CreateDirectory(Path.Combine(HmiReadingStore.Root(dir.Path), "probe"));

        Assert.Equal(Path.Combine(HmiReadingStore.Root(dir.Path), "20261127-090000-000"), HmiReadingStore.Newest(dir.Path)!.Dir);
    }

    [Fact]
    public void Only_the_five_newest_readings_stay()
    {
        using var dir = new TempDir();
        for (var day = 20; day <= 26; day++) HmiTestData.Project().Save(Path.Combine(HmiReadingStore.Root(dir.Path), "202611" + day + "-100000-000"));
        Directory.CreateDirectory(Path.Combine(HmiReadingStore.Root(dir.Path), "probe"));

        var removed = HmiReadingStore.Prune(dir.Path);

        // The two oldest go, the newest first.
        Assert.Equal(new[] { "20261121-100000-000", "20261120-100000-000" }, removed);
        Assert.Equal(6, Directory.GetDirectories(HmiReadingStore.Root(dir.Path)).Length);
    }
}
