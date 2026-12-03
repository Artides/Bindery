// M0 spike — throwaway code. 10,000 messages C# → Swift → C#, compared byte for byte.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Bindery.Spike;

public static class SpikeRunner
{
    public const int MessageCount = 10_000;
    private static readonly byte[] s_header = [5, (byte)'s', (byte)'p', (byte)'i', (byte)'k', (byte)'e'];

    public static async Task<string> RunAsync()
    {
        var pending = new ConcurrentDictionary<int, byte[]>();
        int mismatches = 0, mainReplies = 0, bgReplies = 0, wrongThread = 0, received = 0;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Transport.Initialize((msg, onMain) =>
        {
            int id = BitConverter.ToInt32(msg, s_header.Length + 1);
            byte mode = msg[s_header.Length];
            if (!pending.TryRemove(id, out var expected) || !expected.AsSpan().SequenceEqual(msg))
                Interlocked.Increment(ref mismatches);
            if (onMain) Interlocked.Increment(ref mainReplies); else Interlocked.Increment(ref bgReplies);
            if ((mode == 1) != onMain) Interlocked.Increment(ref wrongThread);
            if (Interlocked.Increment(ref received) == MessageCount) done.TrySetResult();
        });

        var rng = new Random(42);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < MessageCount; i++)
        {
            int size = rng.Next(0, 4096);
            var msg = new byte[s_header.Length + 1 + 4 + size];
            s_header.CopyTo(msg, 0);
            msg[s_header.Length] = (byte)(i % 2); // half replied on main, half on background
            BitConverter.TryWriteBytes(msg.AsSpan(s_header.Length + 1), i);
            rng.NextBytes(msg.AsSpan(s_header.Length + 5));
            pending[i] = msg;
            Transport.Send(msg);
        }

        var finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(60)));
        sw.Stop();
        bool timeout = finished != done.Task;
        bool pass = !timeout && mismatches == 0 && wrongThread == 0 && pending.IsEmpty
                    && mainReplies > 0 && bgReplies > 0;
        return $"BINDERY_M0 RESULT: {(pass ? "PASS" : "FAIL")} received={received}/{MessageCount} " +
               $"mismatches={mismatches} mainThreadReplies={mainReplies} backgroundReplies={bgReplies} " +
               $"wrongThread={wrongThread} timeout={timeout} elapsedMs={sw.ElapsedMilliseconds} " +
               $"runtime={RuntimeInfo()}";
    }

    private static string RuntimeInfo() =>
        $"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription};" +
        $"dynamicCode={RuntimeFeature.IsDynamicCodeSupported};compiled={RuntimeFeature.IsDynamicCodeCompiled}";
}
