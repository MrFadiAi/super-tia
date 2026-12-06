using SuperTia.Contracts;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// One writer per machine: the lock that the TIA tools and the roll-out share, taken on the thread that writes and
/// given back there; a second session waits, or hears who keeps it. Every test uses a lock of its own name, so that
/// it never meets a Super Tia that works on this computer.
/// </summary>
[Collection("write lock")]
public class WriteLockTests
{
    private static MachineWriteLock Fresh() => new("SuperTia.Tests." + Guid.NewGuid().ToString("N"));

    [Fact]
    public void The_First_Takes_It_And_The_Second_On_Another_Thread_Waits_Or_Hears_Who_Has_It()
    {
        var gate = Fresh();
        using var first = gate.Enter("download_plc", TimeSpan.Zero, out var busyFirst);
        Assert.NotNull(first);
        Assert.Null(busyFirst);
        Assert.Equal("download_plc", first!.What);

        // A mutex belongs to its thread: the second ask comes from another thread.
        MachineWriteLock.Held? second = null;
        string? busySecond = null;
        var other = new Thread(() => second = gate.Enter("update_block_logic", TimeSpan.FromMilliseconds(200), out busySecond));
        other.Start();
        other.Join();
        Assert.Null(second);
        Assert.NotNull(busySecond);
        Assert.Contains("Another Super Tia session is writing to TIA Portal", busySecond);
        Assert.Contains("update_block_logic waited", busySecond);
    }

    [Fact]
    public void After_The_Holder_Gives_It_Back_The_Next_One_Gets_It()
    {
        var gate = Fresh();
        using (gate.Enter("a", TimeSpan.Zero, out _)) { }

        using var second = gate.Enter("b", TimeSpan.Zero, out var busy);
        Assert.NotNull(second);
        Assert.Null(busy);
    }

    [Fact]
    public void A_Waiting_Session_Gets_The_Lock_When_The_Holder_Is_Done()
    {
        var gate = Fresh();
        using var first = gate.Enter("a long copy", Timeout.InfiniteTimeSpan, out _);
        MachineWriteLock.Held? waited = null;
        var other = new Thread(() => waited = gate.Enter("after it", TimeSpan.FromSeconds(10), out _));
        other.Start();
        Thread.Sleep(150);
        Assert.Null(waited); // still waiting
        first!.Dispose();
        Assert.True(other.Join(TimeSpan.FromSeconds(10)));
        Assert.NotNull(waited);
        waited!.Dispose();
    }

    [Fact]
    public void A_Holder_That_Ends_Without_Giving_The_Lock_Back_Loses_It()
    {
        // A Super Tia session that crashes while it writes: the next one gets the lock and goes on.
        var gate = Fresh();
        var taken = new ManualResetEventSlim();
        var taker = new Thread(() =>
        {
            using var held = gate.Enter("a session that dies", TimeSpan.Zero, out _);
            taken.Set();
            // The thread ends with the mutex in hand: the operating system abandons it.
        });
        taker.Start();
        taken.Wait();
        taker.Join();

        using var next = gate.Enter("the next session", TimeSpan.FromSeconds(5), out var busy);
        Assert.NotNull(next);
        Assert.Null(busy);
    }

    [Fact]
    public void Giving_It_Back_Twice_Changes_Nothing()
    {
        var gate = Fresh();
        var held = gate.Enter("once", TimeSpan.Zero, out _);
        held!.Dispose();
        held.Dispose();
        using var second = gate.Enter("twice", TimeSpan.Zero, out _);
        Assert.NotNull(second);
    }

    [Fact]
    public void The_Shared_Lock_Is_Named_For_Every_Session()
    {
        Assert.Equal("SuperTia.Write", MachineWriteLock.GlobalName);
        Assert.Equal(MachineWriteLock.GlobalName, MachineWriteLock.Shared.Name);
        Assert.Equal(TimeSpan.FromMinutes(15), MachineWriteLock.DefaultWait);
    }
}

/// <summary>Which requests of the worker change a project or a PLC, and so take the lock.</summary>
public class WriteGateTests
{
    [Theory]
    [InlineData("update_block_logic")]
    [InlineData("delete_block")]
    [InlineData("compile_check")]
    [InlineData("create_tag")]
    [InlineData("download_plc")]
    [InlineData("start_plc")]
    [InlineData("stop_plc")]
    [InlineData("open_project")]
    [InlineData("save_project")]
    [InlineData("close_project")]
    [InlineData("knowhow_unlock")]
    [InlineData("import_hmi_screen")]
    [InlineData("create_subnet")]
    public void Writing_Compiling_Downloading_And_The_Project_Take_The_Lock(string method) => Assert.True(WriteGate.Exclusive(method));

    [Theory]
    [InlineData("list_plcs")]
    [InlineData("list_blocks")]
    [InlineData("get_block_content")]
    [InlineData("find_tags")]
    [InlineData("browse_project_tree")]
    [InlineData("read_block_interface")]
    [InlineData("export_tag_table_xml")]
    [InlineData("get_project_status")]
    [InlineData("get_tia_version")]
    [InlineData("scan_project")]
    [InlineData("read_batch")]
    [InlineData("extract_plc_blocks")]
    [InlineData("browse_hmi_screens")]
    [InlineData("merge")]
    [InlineData(null)]
    [InlineData("")]
    public void Reads_Run_Side_By_Side_With_Other_Sessions(string? method) => Assert.False(WriteGate.Exclusive(method));
}
