using System;

namespace SuperTia.Contracts;

/// <summary>One requested live value: an absolute address plus an optional decode type.</summary>
public sealed record PlcValueItemInfo(string Address, string? Type);

/// <summary>One read live value, or the honest per-item error.</summary>
public sealed record PlcValueReadInfo(
    string Address,
    string? Type,
    bool Success,
    string? Value,
    string? Error);

/// <summary>
/// The answer of <c>read_plc_values</c>: per-item results with succeeded/failed/total counts and
/// a connection note naming the CPU endpoint actually used.
/// </summary>
public sealed record PlcValueReadResultInfo(
    string Cpu,
    string? Ip,
    int Rack,
    int Slot,
    string? ConnectionNote,
    int Succeeded,
    int Failed,
    int Total,
    bool Truncated,
    System.Collections.Generic.List<PlcValueReadInfo> Items);
