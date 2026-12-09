using System.Diagnostics;
using Bindery;

namespace Contoso.Greeter.Samples;

/// <summary>
/// End-to-end checks of the Greeter module, shared by the .NET for iOS and the MAUI sample apps.
/// Each prints a BINDERY_TEST line for run-sim.sh.
/// </summary>
public static class SelfTests
{
    public const string SelfTestUrl = "greeter://self-test?step=1";

    /// <param name="disposeContainer">Disposes the DI container: the last check, it ends the Bindery session.</param>
    /// <param name="openSystemUrl">Opens a URL through the OS, so that it comes back through the host's lifecycle hook.</param>
    public static async Task<bool> RunAsync(IGreeterService greeter, Func<ValueTask> disposeContainer, Func<string, Task>? openSystemUrl = null, Func<Task>? showNativePanel = null, bool? mainThreadCallsBeforeContainer = null)
    {
        var tests = new (string Name, Func<Task> Body)[]
        {
            ("greet", async () =>
            {
                var g = await greeter.GreetAsync(new GreetingRequest("Ada", "it-IT", Mood.Happy));
                Expect(g.Text == "Hi there, Ada! (it-IT)", $"text '{g.Text}'");
                Expect(g.Length == g.Text.Length, $"length {g.Length}");
                Expect(g.CreatedAt.Kind == DateTimeKind.Utc && (DateTime.UtcNow - g.CreatedAt).Duration() < TimeSpan.FromMinutes(1), $"createdAt {g.CreatedAt:o}");
                var plain = await greeter.GreetAsync(new GreetingRequest("Bob", null, Mood.Neutral));
                Expect(plain.Text == "Hello, Bob!", $"text '{plain.Text}'");
            }),
            ("add", async () => Expect(await greeter.AddAsync(40, 2) == 42, "40 + 2")),
            ("typed-error", async () =>
            {
                var ex = await Throws<NativeServiceException>(() => greeter.FailAsync("quota", "Quota exceeded"));
                Expect(ex.Code == "quota" && ex.Message == "Quota exceeded", $"{ex.Code}: {ex.Message}");
                string side = OperatingSystem.IsAndroid() ? "kotlin" : "swift";
                Expect(ex.Details.TryGetValue("source", out var s) && s == side, "details");
                var overflow = await Throws<NativeServiceException>(() => greeter.AddAsync(int.MaxValue, 1));
                Expect(overflow.Code == "overflow", overflow.Code);
            }),
            ("not-implemented", async () =>
            {
                var ex = await Throws<NativeMethodNotImplementedException>(greeter.NotImplementedYetAsync);
                Expect(ex.ServiceId == "contoso.greeter/greeter" && ex.MethodId == "notImplementedYet", $"{ex.ServiceId}.{ex.MethodId}");
            }),
            ("echo-all-types", async () =>
            {
                var sent = Sample();
                var back = await greeter.EchoAsync(sent);
                Compare(sent, back);
                var empty = sent with { MaybeInt = null, MaybeText = null, MaybeChild = null, Numbers = [], Words = [], Items = [], Prices = [], Blob = [], Deep = [] };
                Compare(empty, await greeter.EchoAsync(empty));
            }),
            ("cancelled-before-send", async () =>
            {
                using var cts = new CancellationTokenSource();
                cts.Cancel();
                await Throws<OperationCanceledException>(() => greeter.GreetAsync(new GreetingRequest("x", null, Mood.Neutral), cts.Token));
            }),
            ("concurrency", async () =>
            {
                var calls = Enumerable.Range(0, 2000).Select(async i => (i, sum: await greeter.AddAsync(i, i))).ToList();
                foreach (var (i, sum) in await Task.WhenAll(calls)) Expect(sum == 2 * i, $"call {i} returned {sum}");
                var greetings = Enumerable.Range(0, 100).Select(async i => (i, g: await greeter.GreetAsync(new GreetingRequest($"n{i}", null, Mood.Neutral)))).ToList();
                foreach (var (i, g) in await Task.WhenAll(greetings)) Expect(g.Text == $"Hello, n{i}!", $"greeting {i}: {g.Text}");
            }),
            ("stream-1000-in-order", async () =>
            {
                var items = new List<int>();
                await foreach (var i in greeter.CountAsync(1000, CancellationToken.None)) items.Add(i);
                Expect(items.SequenceEqual(Enumerable.Range(0, 1000)), $"got {items.Count} items");
            }),
            ("stream-error", async () =>
            {
                var items = new List<int>();
                var ex = await Throws<NativeServiceException>(async () =>
                {
                    await foreach (var i in greeter.FailingCountAsync(3, CancellationToken.None)) items.Add(i);
                });
                Expect(ex.Code == "streamFailed" && items.SequenceEqual([0, 1, 2]), $"{ex.Code} after {items.Count}");
            }),
            ("stream-cancel-stops-native", async () =>
            {
                int before = (await greeter.CancellationReportAsync()).StreamsStopped;
                using var cts = new CancellationTokenSource();
                int seen = 0;
                await Throws<OperationCanceledException>(async () =>
                {
                    await foreach (var _ in greeter.TickAsync(5, cts.Token))
                        if (++seen == 5) cts.Cancel();
                });
                Expect(await Eventually(async () => (await greeter.CancellationReportAsync()).StreamsStopped == before + 1), "the Swift stream did not stop");
            }),
            ("stream-early-exit-stops-native", async () =>
            {
                int before = (await greeter.CancellationReportAsync()).StreamsStopped;
                await foreach (var i in greeter.TickAsync(5, CancellationToken.None)) if (i == 2) break;
                Expect(await Eventually(async () => (await greeter.CancellationReportAsync()).StreamsStopped == before + 1), "the Swift stream did not stop");
            }),
            ("cancel-reaches-handler", async () =>
            {
                int before = (await greeter.CancellationReportAsync()).HandlersCancelled;
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
                var sw = Stopwatch.StartNew();
                await Throws<OperationCanceledException>(() => greeter.WaitForCancellationAsync(cts.Token));
                Expect(sw.Elapsed < TimeSpan.FromSeconds(5), "cancellation took too long");
                Expect(await Eventually(async () => (await greeter.CancellationReportAsync()).HandlersCancelled == before + 1), "the Swift handler did not observe the cancellation");
            }),
            ("reverse-service", async () =>
            {
                Expect(await greeter.GreetCurrentUserAsync() == "Hello, Ada!", "user name from the host");
                Expect(await greeter.CheckedDoubleAsync(21) == 42, "validated value");
                var ex = await Throws<NativeServiceException>(() => greeter.CheckedDoubleAsync(-1));
                Expect(ex.Code == "negative" && ex.Details.GetValueOrDefault("value") == "-1", $"{ex.Code}: {ex.Message}");
                var parallel = await Task.WhenAll(Enumerable.Range(0, 50).Select(i => greeter.CheckedDoubleAsync(i)));
                Expect(parallel.SequenceEqual(Enumerable.Range(0, 50).Select(i => i * 2)), "parallel reverse calls");
            }),
            ("synchronous", () =>
            {
                Expect(greeter.AddNow(2, 3) == 5, "sum");
                try { greeter.FailNow("quota", "Too many"); Expect(false, "FailNow returned"); }
                catch (NativeServiceException ex) { Expect(ex.Code == "quota" && ex.Message == "Too many", $"{ex.Code}: {ex.Message}"); }
                Expect(!greeter.IsOnMainThreadNow(), "a synchronous handler left the calling thread");
                Expect(greeter.IsOnMainThreadSynchronized(), "[MainThread] synchronous method ran off the main thread");
                var sums = new int[200];
                Parallel.For(0, sums.Length, i => sums[i] = greeter.AddNow(i, i));
                Expect(sums.Select((sum, i) => sum == 2 * i).All(same => same), "concurrent synchronous calls");
                Expect(mainThreadCallsBeforeContainer ?? true, "synchronous calls from the main thread, before the container existed");
                return Task.CompletedTask;
            }),
            ("main-thread", async () =>
            {
                Expect(await greeter.IsOnMainThreadAsync(), "[MainThread] method ran off the main thread");
                Expect(!await greeter.IsOnMainThreadUnannotatedAsync(), "unannotated method ran on the main thread");
            }),
            ("present-view-controller", async () =>
                Expect(await greeter.PresentAndDismissAsync("Bindery") == "Bindery", "title")),
            ("vendor-frameworks", async () =>
            {
                var versions = await greeter.VendorVersionsAsync();
                Expect(versions == new VendorVersions("2.4.0", "1.0.3"), versions.ToString());
                int first = await greeter.TrackAsync("launch");
                Expect(await greeter.TrackAsync("tap") == first + 1, "analytics counter");
                // FNV-1a("hello") = 0x4F9F2CAB
                Expect(await greeter.ChecksumAsync("hello"u8.ToArray()) == 0x4F9F2CAB, "checksum");
            }),
            ("swift-package", async () => Expect(await greeter.HypotenuseAsync(3, 4) == 5, "hypot(3, 4)")),
            ("markdown-sdk", async () =>
            {
                string text = await greeter.RenderMarkdownAsync("**Bindery** joins _two_ worlds");
                Expect(text.Trim() == "Bindery joins two worlds", $"'{text}'");
            }),
            ("activity-result", async () =>
            {
                if (!OperatingSystem.IsAndroid()) { await Throws<NativeMethodNotImplementedException>(() => greeter.ActivityResultAsync("x")); return; }
                Expect(await greeter.ActivityResultAsync("ada") == "echo:ada", "value returned by the activity");
                var parallel = await Task.WhenAll(greeter.ActivityResultAsync("1"), greeter.ActivityResultAsync("2"));
                Expect(parallel.SequenceEqual(["echo:1", "echo:2"]), string.Join(",", parallel));
            }),
            ("permissions", async () =>
            {
                if (!OperatingSystem.IsAndroid()) return;
                // INTERNET is a normal permission, granted at install; READ_CONTACTS is not declared by the app, so the
                // system denies it at once, without a dialog, through the core's transparent activity.
                var result = await greeter.RequestPermissionsAsync(["android.permission.INTERNET", "android.permission.READ_CONTACTS"]);
                Expect(result.GetValueOrDefault("android.permission.INTERNET") && !result.GetValueOrDefault("android.permission.READ_CONTACTS", true),
                    string.Join(",", result.Select(p => $"{p.Key}={p.Value}")));
            }),
            ("open-url", async () =>
            {
                Expect(await BinderyLifecycle.OpenUrlAsync(new Uri(SelfTestUrl)), "the handler did not handle the URL");
                Expect(await greeter.LastOpenedUrlAsync() == SelfTestUrl, "last URL");
                Expect(!await BinderyLifecycle.OpenUrlAsync(new Uri("https://example.com/")), "foreign scheme handled");
            }),
            ("memory-100k-messages", async () =>
            {
                await Batches(10_000);
                long managedBefore = GC.GetTotalMemory(forceFullCollection: true);
                long footprintBefore = Footprint.Bytes();
                await Batches(100_000);
                long managedGrowth = GC.GetTotalMemory(forceFullCollection: true) - managedBefore;
                long footprintGrowth = Footprint.Bytes() - footprintBefore;
                Console.WriteLine($"BINDERY_TEST memory: managed {managedGrowth / 1024} KB, footprint {footprintGrowth / 1024} KB (of {footprintBefore / 1024 / 1024} MB)");
                Expect(managedGrowth < 4 * 1024 * 1024, $"managed heap grew by {managedGrowth / 1024} KB");
                Expect(footprintGrowth < 32 * 1024 * 1024, $"footprint grew by {footprintGrowth / 1024} KB");

                async Task Batches(int total)
                {
                    for (int done = 0; done < total; done += 500)
                        await Task.WhenAll(Enumerable.Range(done, 500).Select(i => greeter.AddAsync(i, 1)));
                }
            }),
            ("native-view", async () =>
            {
                if (showNativePanel is not null) await showNativePanel();
            }),
            ("dispose-fails-pending", async () =>
            {
                var pending = greeter.WaitForCancellationAsync();
                await Task.Delay(100);
                await disposeContainer();
                await Throws<ObjectDisposedException>(() => pending);
            }),
        };

        bool ok = openSystemUrl is null || await SystemUrlAsync(greeter, openSystemUrl);
        foreach (var (name, body) in tests)
        {
            try { await body(); Console.WriteLine($"BINDERY_TEST {name}: PASS"); }
            catch (Exception ex) { ok = false; Console.WriteLine($"BINDERY_TEST {name}: FAIL {ex}"); }
        }
        Console.WriteLine($"BINDERY_TEST RESULT: {(ok ? "PASS" : "FAIL")}");
        return ok;
    }

    private static AllTypes Sample() => new(
        Flag: true, Text: "héllo \"wörld\" ☃ \n\t", Int32: int.MinValue, Int64: long.MaxValue,
        Single: 3.25f, Double: Math.PI, Amount: 79228162514264337593543950335m, Mood: Mood.Grumpy,
        MaybeInt: -7, MaybeText: "", Numbers: [1, -2, int.MaxValue], Words: ["a", "b"],
        Items: [new Nested("one", 1.5m), new Nested("none", null)],
        Prices: new() { ["eur"] = 0.0000001m, ["usd"] = -12.34m },
        Blob: [0, 1, 254, 255], When: new DateTime(2026, 2, 28, 23, 59, 58, 123, DateTimeKind.Utc),
        WhenOffset: new DateTimeOffset(2026, 7, 1, 8, 30, 0, 456, TimeSpan.FromHours(2)), Id: Guid.NewGuid(),
        Child: new Nested("child", 0m), MaybeChild: new Nested("maybe", 42m),
        Deep: new() { ["k"] = [Guid.Empty, null, Guid.NewGuid()] });

    private static void Compare(AllTypes a, AllTypes b)
    {
        Expect(a.Flag == b.Flag && a.Text == b.Text && a.Int32 == b.Int32 && a.Int64 == b.Int64, "scalars");
        Expect(a.Single.Equals(b.Single) && a.Double.Equals(b.Double), $"floats {b.Single} {b.Double:R}");
        Expect(a.Amount == b.Amount, $"decimal {b.Amount}");
        Expect(a.Mood == b.Mood && a.MaybeInt == b.MaybeInt && a.MaybeText == b.MaybeText, "enum/nullables");
        Expect(a.Numbers.SequenceEqual(b.Numbers) && a.Words.SequenceEqual(b.Words) && a.Items.SequenceEqual(b.Items), "lists");
        Expect(a.Prices.Count == b.Prices.Count && a.Prices.All(p => b.Prices.TryGetValue(p.Key, out var v) && v == p.Value), "dictionary");
        Expect(a.Blob.AsSpan().SequenceEqual(b.Blob), "blob");
        Expect(a.When == b.When && b.When.Kind == DateTimeKind.Utc, $"DateTime {b.When:o}");
        Expect(a.WhenOffset == b.WhenOffset && a.WhenOffset.Offset == b.WhenOffset.Offset, $"DateTimeOffset {b.WhenOffset:o}");
        Expect(a.Id == b.Id && a.Child == b.Child && a.MaybeChild == b.MaybeChild, "guid/nested");
        Expect(a.Deep.Count == b.Deep.Count && a.Deep.All(p => b.Deep.TryGetValue(p.Key, out var v) && v.SequenceEqual(p.Value)), "deep");
    }

    /// <summary>
    /// Opens a <c>greeter://</c> URL through the system (<paramref name="openUrl"/>) and waits until the handler
    /// receives it: the URL goes through the host's real hook, the scene delegate line or a MAUI lifecycle callback.
    /// </summary>
    public static async Task<bool> SystemUrlAsync(IGreeterService greeter, Func<string, Task> openUrl)
    {
        string url = $"greeter://system/{Guid.NewGuid():N}";
        bool ok = false;
        try
        {
            await openUrl(url);
            for (var sw = Stopwatch.StartNew(); !ok && sw.Elapsed < TimeSpan.FromSeconds(10); await Task.Delay(50))
                ok = await greeter.LastOpenedUrlAsync() == url;
        }
        catch (Exception ex) { Console.WriteLine($"BINDERY_TEST system-url: FAIL {ex}"); return false; }
        Console.WriteLine($"BINDERY_TEST system-url: {(ok ? "PASS" : "FAIL url not delivered to the handler")}");
        return ok;
    }

    private static async Task<bool> Eventually(Func<Task<bool>> condition)
    {
        for (var sw = Stopwatch.StartNew(); sw.Elapsed < TimeSpan.FromSeconds(3); await Task.Delay(20))
            if (await condition()) return true;
        return false;
    }

    /// <summary>Call on the main thread: synchronous handlers run inline there, <c>[MainThread]</c> or not.</summary>
    public static bool SynchronousCallsOnMainThread(IGreeterService greeter) =>
        greeter.IsOnMainThreadNow() && greeter.IsOnMainThreadSynchronized() && greeter.AddNow(2, 3) == 5;

    private static void Expect(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("expectation failed: " + what);
    }

    private static async Task<T> Throws<T>(Func<Task> call) where T : Exception
    {
        try { await call(); }
        catch (T ex) { return ex; }
        throw new InvalidOperationException($"expected {typeof(T).Name}");
    }
}
