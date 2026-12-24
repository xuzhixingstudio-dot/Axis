namespace UniHub.UI;

/// <summary>Counts pointer drags in progress. While one runs, nothing under the pointer may be rebuilt.</summary>
internal static class DragGuard
{
    static int depth;
    public static bool Active => depth > 0;
    public static event Action? Released;
    public static void Enter() => depth++;
    public static void Exit()
    {
        if (depth == 0) return;
        if (--depth == 0) Released?.Invoke();
    }
}

/// <summary>
/// Incremental updates for the page tree. A binding writes one value into a control that already exists, and only when that
/// value changed. A region rebuilds its part of the page, and only when its key changed. No WinUI types, so it is unit tested.
/// </summary>
internal sealed class Binder
{
    sealed class Scope { public readonly List<Node> Nodes = []; }
    abstract class Node
    {
        public string? Lane;
        public abstract void Update(Pass pass);
        // Values the user has asked for but the device has not confirmed stay on screen until its queue is empty.
        protected bool Waiting(Pass pass) => Lane != null && pass.Pending(Lane);
        protected bool Forced(Pass pass) => pass.Settled != null && Lane != null && (pass.Settled == WriteQueue.Everything || pass.Settled == Lane);
    }
    readonly record struct Pass(bool Structural, Func<string, bool> Pending, string? Settled);

    sealed class Always(Action run) : Node { public override void Update(Pass pass) => run(); }

    sealed class Value<T>(Func<T> read, Action<T> apply, Func<T, T, bool> same, Func<bool>? held) : Node
    {
        T last = default!;
        bool set, missed;
        public override void Update(Pass pass)
        {
            if (set && Waiting(pass)) return;
            if (set && held?.Invoke() == true) { missed |= Forced(pass); return; }
            var next = read();
            if (set && !missed && !Forced(pass) && same(last, next)) return;
            missed = false;
            last = next;
            set = true;
            apply(next);
        }
    }

    sealed class Part<T>(Binder owner, Func<T> key, Action build, Func<T, T, bool> same) : Node
    {
        T last = default!;
        Scope? scope;
        public override void Update(Pass pass)
        {
            if (scope == null || pass.Structural && !Waiting(pass))
            {
                var next = key();
                if (scope == null || !same(last, next))
                {
                    last = next;
                    var outer = owner.current;
                    scope = owner.current = new Scope();
                    try { build(); }
                    finally { owner.current = outer; }
                    owner.Rebuilt++;
                    return;
                }
            }
            Run(scope, pass);
        }
    }

    readonly Scope root = new();
    Scope current;
    bool running, again;
    string? settleAgain;
    public Binder() => current = root;

    /// <summary>How many regions were built so far. Tests use it to prove that a page was left alone.</summary>
    public int Rebuilt { get; private set; }

    void Add(Node node, string? lane)
    {
        node.Lane = lane;
        current.Nodes.Add(node);
        node.Update(new(true, _ => false, null));
    }

    /// <param name="lane">Device whose pending writes hold this value back.</param>
    /// <param name="held">True while the user is editing the control.</param>
    public void Bind<T>(Func<T> read, Action<T> apply, Func<T, T, bool>? eq = null, string? lane = null, Func<bool>? held = null) =>
        Add(new Value<T>(read, apply, eq ?? EqualityComparer<T>.Default.Equals, held), lane);

    public void Region<T>(Func<T> key, Action build, Func<T, T, bool>? eq = null, string? lane = null) =>
        Add(new Part<T>(this, key, build, eq ?? EqualityComparer<T>.Default.Equals), lane);

    /// <summary>Runs on every update, for readings that change with each sample.</summary>
    public void Each(Action run) => Add(new Always(run), null);

    static void Run(Scope scope, Pass pass)
    {
        // Applying a value can add bindings to this scope. They have already run once.
        for (int i = 0, n = scope.Nodes.Count; i < n; i++) scope.Nodes[i].Update(pass);
    }

    /// <param name="structural">False while something is being dragged: values update, regions stay.</param>
    /// <param name="settled">A device whose writes just finished. Its controls take the hardware value even if the snapshot did not change.</param>
    public void Refresh(bool structural = true, Func<string, bool>? pending = null, string? settled = null)
    {
        if (running) { again = true; settleAgain = settleAgain != null && settled != null && settled != settleAgain ? WriteQueue.Everything : settled ?? settleAgain; return; }
        running = true;
        try
        {
            for (int guard = 0; guard < 4; guard++)
            {
                again = false;
                Run(root, new(structural, pending ?? (_ => false), settled));
                if (!again) break;
                (settled, settleAgain) = (settleAgain, null);
            }
        }
        finally { running = false; }
    }
}
