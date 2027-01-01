using System.Collections.ObjectModel;
using System.IO;
using System.Collections.Specialized;
using System.ComponentModel;
using ManagedShell.WindowsTasks;

namespace Umbra.Shell.Tasks;

/// <summary>
/// Maintains the bar's slots, in one order that covers pinned and running applications alike.
/// </summary>
/// <remarks>
/// <para>
/// Layout comes from <see cref="BarOrder"/>; see it for the rule and for why the row is no longer
/// segregated into a pinned section and a running tail.
/// </para>
/// <para>
/// Slots are updated in place rather than rebuilt. Replacing the collection on every window change
/// would work, but it would also throw away and recreate every icon and every binding each time any
/// window anywhere opened, closed or changed title — which on a busy desktop is constant. It is
/// also what lets the row animate: the panel slides a container to its new position by recognising
/// it, and a container that was destroyed and recreated has nowhere to slide from.
/// </para>
/// </remarks>
internal sealed class TaskbarModel : IDisposable
{
    private readonly ICollectionView _windows;
    private readonly PinSettings _pins;
    private readonly BarOrder _order = new();
    private readonly ShortcutResolver _shortcuts = new();
    private readonly AppIconResolver _icons = new();
    private readonly PackagedAppNames _packagedNames;
    private readonly PackagedExecutable _packages;
    private readonly PinPresence _presence;
    private readonly DeadPinWatch _deadPins = new();
    private readonly Func<long> _clock;
    private readonly System.Windows.Threading.Dispatcher _dispatcher;
    private System.Windows.Threading.DispatcherTimer? _recheck;

    public TaskbarModel(
        ICollectionView windows,
        PinSettings pins,
        PackagedAppNames? packagedNames = null,
        PackagedExecutable? packages = null,
        PinPresence? presence = null,
        Func<long>? clock = null,
        Func<ApplicationWindow, string?>? processAppId = null)
    {
        _processAppId = processAppId ?? (window => ProcessAppId.For(window.Handle));
        _windows = windows;
        _pins = pins;
        _packagedNames = packagedNames ?? PackagedAppNames.Shared;
        _packages = packages ?? PackagedExecutable.Shared;
        _presence = presence ?? new PinPresence(_packages, _shortcuts);
        _clock = clock ?? (() => Environment.TickCount64);
        _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;

        if (_windows is INotifyCollectionChanged observable)
            observable.CollectionChanged += OnWindowsChanged;

        _pins.Changed += OnPinsChanged;
        _pins.Reordered += OnPinsReordered;
        _pins.Rekeyed += OnPinRekeyed;
        Rebuild();
    }

    /// <summary>The bar's slots, in display order.</summary>
    public ObservableCollection<TaskbarSlot> Slots { get; } = [];

    /// <summary>
    /// Icon resolution, shared by every slot so that one cache and one wedged-path list serve the
    /// whole row. Exposed for the icon-source setting, which applies live.
    /// </summary>
    public AppIconResolver Icons => _icons;

    /// <summary>
    /// Tells every slot to re-pick its icon. For when the icon-source setting changes.
    /// </summary>
    /// <remarks>
    /// Nothing is re-resolved — both answers are already cached — so this is a repaint rather
    /// than a round of shell calls.
    /// </remarks>
    public void RefreshIcons()
    {
        foreach (TaskbarSlot slot in Slots) slot.RaiseIconChanged();
    }

    /// <summary>
    /// Refreshes which slot owns the foreground window. Called from the bar's existing tick rather
    /// than a timer of its own; Windows does not push foreground changes to us and ManagedShell's
    /// own tracking is not reliable enough to drive the indicator.
    /// </summary>
    public void UpdateForeground(IntPtr foreground)
    {
        foreach (TaskbarSlot slot in Slots) slot.SetForeground(foreground);
    }

    /// <summary>
    /// Moves an application to a new position in the row, for drag-reordering.
    /// </summary>
    /// <param name="key">The application to move. Pinned or not — the row does not distinguish.</param>
    /// <param name="index">Where to move it to, clamped to the row.</param>
    /// <param name="persist">
    /// Whether to write the pin file. A drag passes through every position between its start and
    /// its end, so the moves it makes on the way are applied in memory and <see cref="PersistOrder"/>
    /// is called once on drop.
    /// </param>
    /// <returns>True when the order actually changed.</returns>
    public bool Move(string key, int index, bool persist = true)
    {
        if (!_order.Move(key, index)) return false;

        Rebuild(persist);
        return true;
    }

    /// <summary>Writes the order the user settled on. Called at the end of a drag.</summary>
    public void PersistOrder() => _pins.Persist();

    public void Dispose()
    {
        if (_windows is INotifyCollectionChanged observable)
            observable.CollectionChanged -= OnWindowsChanged;

        _pins.Changed -= OnPinsChanged;
        _pins.Reordered -= OnPinsReordered;
        _pins.Rekeyed -= OnPinRekeyed;
        _recheck?.Stop();

        foreach (TaskbarSlot slot in Slots) slot.Detach();
        Slots.Clear();
    }

    private void OnWindowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void OnPinsChanged() => Rebuild();

    // Another bar's row: the pins are shared by every bar, and the order of them has to be too.
    private void OnPinsReordered(object? source)
    {
        if (ReferenceEquals(source, this)) return;

        _followPins = true;
        Rebuild();
    }

    private void OnPinRekeyed(string oldKey, string newKey) => _order.Rename(oldKey, newKey);

    /// <summary>Whether the next rebuild takes the pins' order rather than giving it.</summary>
    private bool _followPins;

    private void Rebuild() => Rebuild(persist: true);

    private void Rebuild(bool persist)
    {
        Dictionary<string, List<ApplicationWindow>> running = GroupRunningWindows();

        RelocatePackagedPins();
        MergePackagedPins();
        MergeHelperPins();
        AdoptMovedApplications(running.Keys);
        AdoptRunningIdentities(running);
        AdoptShortcutTargets(running.Keys);
        GiveWindowsToTheirPins(running);
        RemoveUninstalledPins(running);
        NamePackagedPins();

        _order.Reconcile([.. _pins.Pins.Select(p => p.Key)], running.Keys);

        if (_followPins)
        {
            _followPins = false;
            _order.FollowPins([.. _pins.Pins.Select(p => p.Key)]);
        }

        IReadOnlyList<string> order = _order.Keys;

        for (int index = 0; index < order.Count; index++)
        {
            string key = order[index];
            PinnedApp? pin = _pins.Pins.FirstOrDefault(p => AppIdentity.Same(p.Key, key));
            List<ApplicationWindow> windows = Lookup(running, key);

            TaskbarSlot? existing = Slots.FirstOrDefault(s => AppIdentity.Same(s.Key, key));

            if (existing is null)
            {
                TaskbarSlot slot = new(key, pin, _shortcuts, _icons, _packagedNames, _packages);
                slot.SetWindows(windows);
                Slots.Insert(Math.Min(index, Slots.Count), slot);
                continue;
            }

            if (!ReferenceEquals(existing.Pin, pin))
            {
                existing.Pin = pin;
                existing.RaisePinChanged();
            }

            existing.SetWindows(windows);

            // A pinned application that is running is the one moment we can see where it really
            // lives, so take it. Writes only when the path actually changed.
            if (pin is not null && windows.Count > 0 && _pins.UpdatePath(key, windows[0].WinFileName))
                existing.RaisePinChanged();

            int current = Slots.IndexOf(existing);
            if (current != index && index < Slots.Count) Slots.Move(current, index);
        }

        // An application that is neither pinned nor running no longer has a place on the bar.
        for (int i = Slots.Count - 1; i >= 0; i--)
        {
            TaskbarSlot slot = Slots[i];
            if (order.Any(k => AppIdentity.Same(k, slot.Key))) continue;

            slot.Detach();
            Slots.RemoveAt(i);
        }

        // The pin file records only pins, so their relative order is read back out of the row —
        // that is the one thing the file can carry across a restart about where the user put them.
        // Written only when it actually changed, because this runs on every window event.
        if (_pins.Reorder(_order.PinnedIn(_pins.IsPinned), this) && persist) _pins.Persist();
    }

    /// <summary>
    /// Moves pins of packaged applications whose recorded version has gone to the version that is
    /// installed now, without waiting for the application to run.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The case <see cref="AdoptMovedApplications"/> cannot reach.</b> That adopts a pin's new
    /// identity from a running window, so a packaged application that updated while closed kept a
    /// pin naming a deleted folder until it was next started some other way. Measured on master
    /// with a WhatsApp pin under 2.2600.50.0 and 2.2644.101.0 installed: an empty slot, and a click
    /// that started nothing. Windows knows where a package family is installed, so the pin can be
    /// moved now.
    /// </para>
    /// <para>
    /// <b>Moved whole: identity, path and place in the row.</b> A path-keyed pin's identity is its
    /// path, so rewriting the path alone would leave the identity naming the old folder, and when
    /// the application next ran its window would get a second slot beside the pin, the duplicate
    /// <see cref="AdoptMovedApplications"/> exists to prevent. The same <c>Rekey</c> and
    /// <c>Rename</c>, so nothing else about the pin changes. A pin keyed by an app ID (one made by
    /// dropping the executable) keeps its key, which carries no version, and only its file moves.
    /// </para>
    /// <para>
    /// Only pins whose recorded executable is missing are looked at, so a working pin is never
    /// touched; and an uninstalled application is left as it is, since nothing is installed to move
    /// it to.
    /// </para>
    /// </remarks>
    private void RelocatePackagedPins()
    {
        foreach (PinnedApp pin in _pins.Pins.ToList())
        {
            if (pin.IsPackaged || PathStillExists(pin.Path)) continue;
            if (_packages.Locate(pin.Path) is not { } installed) continue;

            bool moved;
            if (AppIdentity.Same(pin.Key, pin.Path))
            {
                moved = _pins.Rekey(pin.Key, installed.Executable);
                if (moved) _order.Rename(pin.Key, installed.Executable);
            }
            else
            {
                moved = _pins.UpdatePath(pin.Key, installed.Executable);
            }

            if (moved)
                Diagnostics.BringUpLog.Write($"pin moved to the installed version: {pin.Name} {pin.Path} -> {installed.Executable}");
        }
    }

    /// <summary>
    /// Removes the pins of applications that have been uninstalled, as Windows does, once
    /// <see cref="DeadPinWatch"/> has seen them gone twice a minute apart.
    /// </summary>
    /// <remarks>
    /// <para>
    /// After the three repairs above, so a pin that can be moved to where its application lives
    /// now is moved rather than judged. A running application is never looked at: its windows are
    /// the proof.
    /// </para>
    /// <para>
    /// <b>A look that is owed must not wait for a window event.</b> On an idle desktop nothing
    /// rebuilds the row, so a one-shot timer is set for the earliest owed look: a suspected pin's
    /// second one, or one a rebuild asked for inside the 30 s interval. It exists only while one
    /// is owed. A healthy pin is otherwise looked at only when the row rebuilds, so an application
    /// uninstalled with no window opening or closing at all is noticed at the next one.
    /// </para>
    /// </remarks>
    private void RemoveUninstalledPins(Dictionary<string, List<ApplicationWindow>> running)
    {
        long now = _clock();
        _deadPins.Keep(_pins.Pins.Select(p => p.Key));

        foreach (PinnedApp pin in _pins.Pins.ToList())
        {
            if (Lookup(running, pin.Key).Count > 0)
            {
                _deadPins.Running(pin.Key, now);
                continue;
            }

            if (!_deadPins.Look(pin.Key, now, () => _presence.Of(pin))) continue;

            if (_pins.RemoveUninstalled(pin.Key))
                Diagnostics.BringUpLog.Write($"pin removed: {pin.Name} is no longer installed ({pin.Path})");
        }

        // A look that waited for the Start Menu index (at startup) comes back once it is read.
        long? due = _deadPins.NextLookIn(now);
        if (_presence.TakeWaitedForIndex())
            due = Math.Min(due ?? long.MaxValue, (long)DeadPinWatch.Interval.TotalMilliseconds);

        ScheduleRecheck(due);
    }

    private void ScheduleRecheck(long? dueInMilliseconds)
    {
        if (dueInMilliseconds is not { } due)
        {
            _recheck?.Stop();
            return;
        }

        if (_recheck is null)
        {
            _recheck = new System.Windows.Threading.DispatcherTimer(
                System.Windows.Threading.DispatcherPriority.Background, _dispatcher);
            _recheck.Tick += (_, _) =>
            {
                _recheck!.Stop();
                Rebuild();
            };
        }

        // A margin past the due time: the tick can land a clock tick early, and a look found not
        // yet due would wait for the next window event. Measured live: a pin due at +30 s was
        // looked at again only at about +65 s.
        _recheck.Stop();
        _recheck.Interval = TimeSpan.FromMilliseconds(due + RecheckMargin);
        _recheck.Start();
    }

    private const long RecheckMargin = 500;

    /// <summary>Whether a confirmation look is scheduled. For tests.</summary>
    internal bool RecheckScheduled => _recheck?.IsEnabled == true;

    /// <summary>When the scheduled look will come, if one is scheduled. For tests.</summary>
    internal TimeSpan? RecheckInterval => RecheckScheduled ? _recheck!.Interval : null;

    /// <summary>Rebuilds the row now, as the recheck timer would. For tests, which drive the clock.</summary>
    internal void Recheck() => Rebuild();

    /// <summary>
    /// Re-points pins whose application has updated into a new directory.
    /// </summary>
    /// <remarks>
    /// Without this the bar shows such an application twice: a pinned icon that can only launch it,
    /// and a running icon that cannot be pinned — and neither can close it, because the pinned one
    /// believes nothing is running. Runs before the row is reconciled so the adopted identity is
    /// what gets laid out, and touches only pins whose own executable has actually gone.
    /// </remarks>
    private void AdoptMovedApplications(IEnumerable<string> runningKeys)
    {
        List<string> live = [.. runningKeys];
        if (live.Count == 0) return;

        foreach (PinnedApp pin in _pins.Pins.ToList())
        {
            // An Apps-folder path is never a file, and its application never moves: it is keyed by
            // an app user model ID, which carries no version directory.
            if (pin.IsPackaged) continue;

            // Squirrel can leave the old version on disk, so its file being there is not proof that
            // the pin is current. Not while the old version is itself still running.
            bool exists = PathStillExists(pin.Path);
            if (exists && live.Any(k => AppIdentity.Same(k, pin.Key))) continue;

            foreach (string key in live)
            {
                if (exists ? !SquirrelApp.IsNewer(pin.Path, key) : !AppIdentity.IsSameApplicationMoved(pin.Path, key)) continue;

                if (_pins.Rekey(pin.Key, key)) _order.Rename(pin.Key, key);
                break;
            }
        }
    }

    /// <summary>
    /// Re-keys path-keyed pins whose application turns out to run under an app user model ID.
    /// </summary>
    /// <remarks>
    /// Only a pin made by dropping an executable can be in this state — one made from a window
    /// already carries the window's identity. See <see cref="AppIdentity.RunningIdentityFor"/>.
    /// The path is kept: it is still the executable, and the new key is not a path.
    /// </remarks>
    private void AdoptRunningIdentities(Dictionary<string, List<ApplicationWindow>> running)
    {
        if (running.Count == 0) return;

        List<(string Key, string? Executable)> windows = RunningExecutables(running);

        foreach (PinnedApp pin in _pins.Pins.ToList())
        {
            if (!AppIdentity.Same(pin.Key, pin.Path)) continue;

            // An application that updated before its first run under Umbra runs from a newer folder
            // than the pin names, and has an app ID, so AdoptMovedApplications cannot know it.
            string path = pin.Path;
            if (!windows.Any(w => AppIdentity.Same(w.Executable, path)))
            {
                bool exists = PathStillExists(path);
                path = windows.Select(w => w.Executable).FirstOrDefault(e =>
                    exists ? SquirrelApp.IsNewer(pin.Path, e) : AppIdentity.IsSameApplicationMoved(pin.Path, e)) ?? path;
            }

            string? key = AppIdentity.RunningIdentityFor(path, windows);
            if (key is null) continue;

            if (_pins.Rekey(pin.Key, key, path)) _order.Rename(pin.Key, key);
        }
    }

    /// <summary>
    /// One pin for a packaged application pinned twice: by its executable, from its window, and by
    /// its app ID, from Windows' taskbar. The app ID's stays; it is the one that outlives an update.
    /// </summary>
    private void MergePackagedPins()
    {
        if (!_pins.Pins.Any(p => p.IsPackaged)) return;

        foreach (PinnedApp pin in _pins.Pins.ToList())
        {
            if (pin.IsPackaged || pin.IsShortcut || _packages.AppIdFor(pin.Path) is not { } appId) continue;
            if (!_pins.Pins.Any(p => p.IsPackaged && AppIdentity.Same(p.Key, appId))) continue;

            if (_pins.Rekey(pin.Key, appId)) _order.Rename(pin.Key, appId);
        }
    }

    /// <summary>
    /// Points a pin made from a helper's window at the application, which is what can be started,
    /// and drops it when the application is pinned already. See <see cref="HelperApp"/>.
    /// </summary>
    private void MergeHelperPins()
    {
        foreach (PinnedApp pin in _pins.Pins.ToList())
        {
            if (pin.IsPackaged || pin.IsShortcut || HelperApp.OwnerOf(pin.Path) is not { } owner) continue;

            string key = _pins.Pins.FirstOrDefault(p => !ReferenceEquals(p, pin) && AppIdentity.Same(p.Path, owner))?.Key
                ?? (AppIdentity.Same(pin.Key, pin.Path) ? owner : pin.Key);

            if (AppIdentity.Same(key, pin.Key)) _pins.UpdatePath(pin.Key, owner);
            else if (_pins.Rekey(pin.Key, key, owner)) _order.Rename(pin.Key, key);
        }
    }

    /// <summary>Reads the Start Menu the first time a window might be known only by it, and looks again after.</summary>
    private void IndexShortcutsOnce()
    {
        if (_indexAsked || _shortcuts.IsIndexed) return;

        _indexAsked = true;
        _shortcuts.IndexInBackground(() => _dispatcher.BeginInvoke(new Action(Rebuild)));
    }

    private bool _indexAsked;

    private readonly Func<ApplicationWindow, string?> _processAppId;

    // A process keeps its app ID for life, and this is asked on every window event.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ApplicationWindow, string> _processAppIds = [];

    /// <summary>Moves windows grouped under a name of their own to the pin they belong to. See <see cref="AppIdentity.PinOf"/>.</summary>
    private void GiveWindowsToTheirPins(Dictionary<string, List<ApplicationWindow>> running)
    {
        bool anyPackaged = _pins.Pins.Any(p => p.IsPackaged);

        foreach ((string key, List<ApplicationWindow> windows) in running.ToList())
        {
            if (_pins.IsPinned(key)) continue;

            foreach (ApplicationWindow window in windows.ToList())
            {
                string? processId = anyPackaged
                    ? _processAppIds.GetValue(window, w => _processAppId(w) ?? string.Empty)
                    : null;

                if (AppIdentity.PinOf(
                        key, window.WinFileName, processId, _pins.Pins,
                        HelperApp.OwnerOf(window.WinFileName), _shortcuts.StartsAs) is not { } pin)
                {
                    if (!AppIdentity.Same(key, window.WinFileName)) IndexShortcutsOnce();
                    continue;
                }

                windows.Remove(window);
                if (!running.TryGetValue(pin, out List<ApplicationWindow>? own)) running[pin] = own = [];
                own.Add(window);
            }

            if (windows.Count == 0) running.Remove(key);
        }
    }

    /// <summary>
    /// Re-keys shortcut pins whose application runs under its executable's path instead of the ID
    /// its shortcut declares. See <see cref="AppIdentity.ShortcutRunningAs"/>.
    /// </summary>
    /// <remarks>The shortcut stays the pin's path: it is what carries the arguments.</remarks>
    private void AdoptShortcutTargets(IEnumerable<string> runningKeys)
    {
        List<PinnedApp> pins = [.. _pins.Pins];
        if (!pins.Any(p => p.IsShortcut)) return;

        List<string> running = [.. runningKeys];

        foreach (PinnedApp pin in pins.Where(p => p.IsShortcut))
        {
            IEnumerable<string?> others = pins
                .Where(p => !ReferenceEquals(p, pin))
                .SelectMany(p => new[] { p.Key, p.IsShortcut ? TargetOf(p.Path) : p.Path });

            if (AppIdentity.ShortcutRunningAs(pin.Key, TargetOf(pin.Path), running, others) is not { } key) continue;
            if (_pins.Rekey(pin.Key, key, pin.Path)) _order.Rename(pin.Key, key);
        }
    }

    // Umbra's own copies, which never change, and this is asked on every window event.
    private readonly Dictionary<string, string?> _shortcutTargets = new(StringComparer.OrdinalIgnoreCase);

    private string? TargetOf(string shortcut)
    {
        if (!_shortcutTargets.TryGetValue(shortcut, out string? target))
        {
            target = ShortcutResolver.TargetOf(shortcut);
            if (target is not null) _shortcutTargets[shortcut] = target;
        }

        return target;
    }

    /// <summary>
    /// Gives packaged applications' pins their own name and Apps-folder path, once the shell has
    /// named them.
    /// </summary>
    /// <remarks>
    /// The pin's key is the app user model ID, so this works for a pin with no window open — the
    /// case that matters, since a closed pin has nothing else to be named from. The name arrives on
    /// a worker; the rebuild it asks for comes back here and finds it.
    /// </remarks>
    private void NamePackagedPins()
    {
        foreach (PinnedApp pin in _pins.Pins.ToList())
        {
            if (pin.IsPackaged)
            {
                if (_packagedNames.Lookup(pin.Key) is { } name) _pins.UpdatePackaged(pin.Key, name);
                else _packagedNames.Request(pin.Key, OnPackagedNameResolved);
                continue;
            }

            // A packaged desktop application pinned by its executable (WhatsApp, Terminal, Claude)
            // is named as the Apps folder names it too. Pins made before that was done carry the
            // file's name: "WhatsApp.Root".
            if (_packages.AppIdFor(pin.Path) is not { } appId) continue;

            if (_packagedNames.Lookup(appId) is { } appName) _pins.Rename(pin.Key, appName);
            else _packagedNames.Request(appId, OnPackagedNameResolved);
        }
    }

    /// <summary>
    /// A packaged pin's name arrived, on the resolver's worker. A named method rather than a
    /// lambda so that <see cref="PackagedAppNames.Request"/> recognises the same model asking
    /// again on every rebuild and tells it once.
    /// </summary>
    private void OnPackagedNameResolved() => _dispatcher.BeginInvoke(new Action(Rebuild));

    private static List<(string Key, string? Executable)> RunningExecutables(
        Dictionary<string, List<ApplicationWindow>> running) =>
        [.. running.SelectMany(group => group.Value.Select(w => (group.Key, w.WinFileName)))];

    /// <summary>
    /// Pins an executable dropped on the bar and puts it where it was dropped.
    /// </summary>
    /// <param name="path">The executable.</param>
    /// <param name="insertAt">
    /// The gap it was dropped into: 0 is before the first icon, <c>Slots.Count</c> after the last.
    /// </param>
    /// <returns>The key it is pinned under.</returns>
    /// <remarks>
    /// Dropping something already pinned moves it rather than pinning it twice, and dropping an
    /// application that is open but unpinned pins the icon that is already there — under the
    /// identity its windows carry, so the two cannot come apart into separate icons.
    /// </remarks>
    public string PinExecutable(string path, int insertAt)
    {
        Dictionary<string, List<ApplicationWindow>> running = GroupRunningWindows();
        string key = AppIdentity.RunningIdentityFor(path, RunningExecutables(running)) ?? path;

        // Raises Changed when it adds, which rebuilds the row with the new pin on the end.
        key = _pins.PinExecutable(key, path);

        // A gap, not a slot: moving an icon rightwards takes it out of the row before putting it
        // back, so every gap to its right is one fewer by the time it is reinserted.
        int current = _order.IndexOf(key);
        int index = current >= 0 && current < insertAt ? insertAt - 1 : insertAt;

        // Writes the pin file itself when the order moves; when it does not, adding already wrote it.
        Move(key, index);

        return key;
    }

    private static bool PathStillExists(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        try
        {
            return File.Exists(path);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private Dictionary<string, List<ApplicationWindow>> GroupRunningWindows()
    {
        Dictionary<string, List<ApplicationWindow>> grouped = new(StringComparer.OrdinalIgnoreCase);

        foreach (object? item in _windows)
        {
            if (item is not ApplicationWindow window) continue;
            if (!window.ShowInTaskbar) continue;

            string? key = AppIdentity.For(window);
            if (key is null) continue;

            if (!grouped.TryGetValue(key, out List<ApplicationWindow>? list))
            {
                list = [];
                grouped[key] = list;
            }

            list.Add(window);
        }

        return grouped;
    }

    private static List<ApplicationWindow> Lookup(
        Dictionary<string, List<ApplicationWindow>> running, string key) =>
        running.TryGetValue(key, out List<ApplicationWindow>? windows) ? windows : [];
}
