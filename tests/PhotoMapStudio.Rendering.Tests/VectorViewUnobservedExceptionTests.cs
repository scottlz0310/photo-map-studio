using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

using PhotoMapStudio.Rendering.Tests.TestSupport;

namespace PhotoMapStudio.Rendering.Tests;

/// <summary>
/// 帯の描画と注記の描画の両方が例外で終わったときに、注記側の例外が <see cref="TaskScheduler.UnobservedTaskException"/> に出ないことを確認する。
/// 利用側のアプリは、このイベントをクラッシュとして扱うことがある。
/// </summary>
public class VectorViewUnobservedExceptionTests
{
    [Fact]
    public async Task 並列描画を途中でキャンセルしても未観測の例外が残らない()
    {
        using var cts = new CancellationTokenSource();
        var style = new RecordingStyle
        {
            OnCall = pass =>
            {
                switch (pass)
                {
                    case "polygons":
                        cts.Cancel();
                        break;
                    case "symbols":
                        // 帯の側がキャンセルするまで待つ。注記の側も、次の確認で必ずキャンセルの例外になる
                        cts.Token.WaitHandle.WaitOne();
                        break;
                }
            },
        };

        IReadOnlyList<Exception> unobserved = await CollectUnobservedAsync(
            () => RenderFailingAsync<OperationCanceledException>(style, cts.Token));

        // ほかのテストの例外を拾わないように、このテストのトークンのキャンセルだけを見る
        Assert.DoesNotContain(unobserved, e => e is OperationCanceledException canceled && canceled.CancellationToken == cts.Token);
    }

    [Fact]
    public async Task 帯と注記の両方が失敗しても未観測の例外が残らない()
    {
        const string LabelFailure = "注記の描画の失敗（未観測の例外の検査）";
        var style = new RecordingStyle
        {
            OnCall = pass => throw new InvalidOperationException(pass == "symbols" ? LabelFailure : "帯の描画の失敗"),
        };

        IReadOnlyList<Exception> unobserved = await CollectUnobservedAsync(
            () => RenderFailingAsync<InvalidOperationException>(style, CancellationToken.None));

        Assert.DoesNotContain(unobserved, e => e.Message == LabelFailure);
    }

    // 描画が使ったタスクをこのメソッドの中に閉じ込め、戻ったあとの GC で回収できるようにする
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task RenderFailingAsync<TException>(IVectorMapStyle style, CancellationToken cancellationToken)
        where TException : Exception
    {
        const int Zoom = 14;
        byte[] tile = MvtTestTile.CreateWater();
        var renderer = new VectorMapRenderer(new MockVectorTileSource(Zoom, (_, _, _) => tile), style);
        var request = new VectorViewRequest(35.0, 135.0, Zoom, 64, 64) { BandCount = 2, ParallelLabels = true };

        await Assert.ThrowsAnyAsync<TException>(() => renderer.RenderViewAsync(request, cancellationToken)).ConfigureAwait(false);
    }

    // 未観測の例外は、失敗したタスクが GC で回収されて、ファイナライザーが走ったときに通知される
    private static async Task<IReadOnlyList<Exception>> CollectUnobservedAsync(Func<Task> action)
    {
        var unobserved = new ConcurrentQueue<Exception>();
        void Record(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            foreach (Exception inner in e.Exception.InnerExceptions)
            {
                unobserved.Enqueue(inner);
            }
        }

        TaskScheduler.UnobservedTaskException += Record;
        try
        {
            await action().ConfigureAwait(false);
            for (int i = 0; i < 5; i++)
            {
                await Task.Delay(20).ConfigureAwait(false);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Record;
        }

        return [.. unobserved];
    }
}
