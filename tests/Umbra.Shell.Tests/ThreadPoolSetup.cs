using System.Runtime.CompilerServices;

namespace Umbra.Shell.Tests;

/// <summary>
/// Gives the suite enough pool threads from the start.
/// </summary>
/// <remarks>
/// Several tests block pool threads on purpose, to stand in for a shell call that never returns, and
/// the classes run in parallel. The pool starts with one thread per core and adds about one a second
/// after that, so on a busy run a worker another test was waiting for could take longer to start
/// than that test's whole patience. Seen as four different icon tests failing once each, always on
/// their 5 s limit and always passing on the next run.
/// </remarks>
internal static class ThreadPoolSetup
{
    [ModuleInitializer]
    internal static void Widen()
    {
        ThreadPool.GetMinThreads(out int workers, out int io);
        ThreadPool.SetMinThreads(Math.Max(workers, 64), io);
    }
}
