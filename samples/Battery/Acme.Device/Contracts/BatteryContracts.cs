using Bindery;

namespace Acme.Device;

[NativeService("battery")]
public interface IBatteryService
{
    Task<BatteryState> GetStateAsync(CancellationToken cancellationToken = default);

    // A stream: native code pushes a value every intervalMs until the caller stops.
    IAsyncEnumerable<BatteryState> WatchAsync(int intervalMs, CancellationToken cancellationToken);

    // Runs on the main thread: it shows a dialog.
    [MainThread]
    Task<bool> ConfirmAsync(string title, string message);
}

public enum ChargeStatus { Unknown, Charging, Discharging, Full }

public sealed record BatteryState(double Level, ChargeStatus Status, DateTime ReadAt);
