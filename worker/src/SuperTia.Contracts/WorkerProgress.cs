using System;
using System.Collections.Generic;

namespace SuperTia.Contracts;

/// <summary>
/// One interim progress line of the worker protocol. When a request carries
/// <see cref="WorkerRequest.Progress"/>, the worker host may write single-line JSON records
/// (camelCase, <c>type</c> serialized first) on stdout BEFORE the one final WorkerResponse line; the
/// client dispatches them to a callback and keeps waiting. The wire shape is
/// <c>{"type":"progress","done":N,"total":M,"message":"..."}</c> — total nullable, message null when
/// the step has no natural text.
/// </summary>
public sealed class WorkerProgress
{
    /// <summary>First serialized property: the line discriminator ("progress").</summary>
    public string Type { get; set; } = "progress";

    /// <summary>Completed units (blocks, screens, operations).</summary>
    public int Done { get; set; }

    /// <summary>Total units when known; null when the op cannot know up front.</summary>
    public int? Total { get; set; }

    /// <summary>Short human-readable status ("block 47/162: FC_VERWERK_RTC").</summary>
    public string? Message { get; set; }

    /// <summary>The exact prefix the host's camelCase serializer produces (Type declared first).</summary>
    public const string LinePrefix = "{\"type\":\"progress\"";

    /// <summary>True when a stdout line is an interim progress record and not the response.</summary>
    public static bool IsProgressLine(string? line) =>
        line is not null && line.StartsWith(LinePrefix, StringComparison.Ordinal);
}

/// <summary>
/// Pure emission throttle for a host-side progress loop: the first unit always reports, then every
/// <paramref name="everyN"/> units or after <paramref name="minInterval"/> since the last line —
/// whichever comes first — so a fast loop does not flood the pipe and a slow one still ticks.
/// </summary>
public sealed class WorkerProgressThrottle
{
    private readonly int _everyN;
    private readonly TimeSpan _minInterval;
    private readonly Func<DateTime> _now;
    private DateTime _lastUtc;
    private int _lastDone = -1;

    public WorkerProgressThrottle(int everyN = 10, TimeSpan? minInterval = null, Func<DateTime>? now = null)
    {
        if (everyN < 1) throw new ArgumentOutOfRangeException(nameof(everyN));
        _everyN = everyN;
        _minInterval = minInterval ?? TimeSpan.FromMilliseconds(500);
        _now = now ?? (() => DateTime.UtcNow);
        _lastUtc = _now() - _minInterval;
    }

    /// <summary>True when a progress line should be emitted for <paramref name="done"/> now.</summary>
    public bool ShouldEmit(int done)
    {
        if (done <= _lastDone) return false;
        var now = _now();
        var first = _lastDone < 0;
        var nGap = done - _lastDone;
        if (first || nGap >= _everyN || now - _lastUtc >= _minInterval)
        {
            _lastDone = done;
            _lastUtc = now;
            return true;
        }
        return false;
    }
}

/// <summary>Host-side serialization of a progress record plus its small pure helpers.</summary>
public static class WorkerProgressWire
{
    /// <summary>
    /// Serializes a progress record to the exact wire line (camelCase, Type first). Lives here so the
    /// host and the client's detector cannot drift; the host calls this instead of hand-building JSON.
    /// Returns null inputs as "no message" by dropping the field (WhenWritingNull semantics applied
    /// manually since Contracts has no System.Text.Json).
    /// </summary>
    public static string Line(int done, int? total, string? message)
    {
        var totalPart = total.HasValue ? ",\"total\":" + total.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        var messagePart = string.IsNullOrEmpty(message)
            ? string.Empty
            : ",\"message\":" + JsonString(message);
        return "{\"type\":\"progress\",\"done\":" + done.ToString(System.Globalization.CultureInfo.InvariantCulture) + totalPart + messagePart + "}";
    }

    /// <summary>Minimal RFC 8259 string escaping (quotes, backslash and the C0 control range).</summary>
    public static string JsonString(string value)
    {
        var sb = new System.Text.StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        return Reuse(sb);
    }

    private static string Reuse(System.Text.StringBuilder sb)
    {
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>Convenience: build the wire line from a record.</summary>
    public static string Line(WorkerProgress p) => Line(p.Done, p.Total, p.Message);

    /// <summary>All keys a progress line may carry — for tests asserting the shape.</summary>
    public static IReadOnlyList<string> Keys => new[] { "type", "done", "total", "message" };
}
