namespace Acme.Device.MauiApp;

public sealed class BatteryPage : ContentPage
{
    private readonly IBatteryService battery;
    private readonly Label level = new() { FontSize = 32, Text = "Reading battery…" };
    private readonly Label status = new();
    private readonly Label lastRead = new();
    private readonly Label message = new();
    private CancellationTokenSource? watch;

    public BatteryPage(IBatteryService battery)
    {
        this.battery = battery;
        Title = "Battery";

        var confirm = new Button { Text = "Test native confirmation" };
        confirm.Clicked += Confirm;
        Content = new VerticalStackLayout
        {
            Padding = 24,
            Spacing = 12,
            Children = { level, status, lastRead, confirm, message }
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        watch?.Cancel();
        var session = new CancellationTokenSource();
        watch = session;
        try
        {
            Show(await battery.GetStateAsync(session.Token), session.Token);
            await foreach (var state in battery.WatchAsync(2000, session.Token))
                Show(state, session.Token);
        }
        catch (OperationCanceledException) when (session.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!session.IsCancellationRequested)
                message.Text = ex.Message;
        }
        finally
        {
            if (watch == session)
                watch = null;
            session.Dispose();
        }
    }

    protected override void OnDisappearing()
    {
        watch?.Cancel();
        base.OnDisappearing();
    }

    private void Show(BatteryState state, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        level.Text = state.Level < 0 ? "Battery level unavailable" : $"{state.Level:P0}";
        status.Text = state.Status.ToString();
        lastRead.Text = $"Last read at {state.ReadAt.ToLocalTime():T}";
    }

    private async void Confirm(object? sender, EventArgs e)
    {
        var button = (Button)sender!;
        button.IsEnabled = false;
        try
        {
            bool accepted = await battery.ConfirmAsync("Battery", "Keep monitoring the battery?");
            message.Text = accepted ? "Confirmed" : "Cancelled";
        }
        catch (Exception ex)
        {
            message.Text = ex.Message;
        }
        finally
        {
            button.IsEnabled = true;
        }
    }
}
