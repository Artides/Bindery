using Bindery;

namespace Contoso.Greeter.App;

/// <summary>End-to-end checks of the Greeter module. Each prints a BINDERY_TEST line for run-sim.sh.</summary>
internal static class SelfTests
{
    public static async Task<bool> RunAsync(IGreeterService greeter)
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
                Expect(ex.Details.TryGetValue("source", out var s) && s == "swift", "details");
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
            }),
        };

        bool ok = true;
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
