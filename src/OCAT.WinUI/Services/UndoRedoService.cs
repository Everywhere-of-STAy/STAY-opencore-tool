using OCAT.WinUI.Models;

namespace OCAT.WinUI.Services;

/// <summary>
/// 文档级撤销/重做栈（新功能）：基于 PlistNode 深拷贝快照。
///
/// 设计要点：
/// - 恢复时保持 Root 引用不变（只把内容灌回现有 Root），避免 SectionPage 等
///   缓存了节点引用的页面彻底失效；页面通过 MainViewModel.DocumentRestored 事件重绑。
/// - "编辑会话"合并：连续敲键只压一次栈（自上次保存/撤销起，间隔超过 2 秒才算新会话），
///   避免逐字符产生海量快照。
/// - 栈深上限 30，防止大配置把内存吃爆。
/// </summary>
public sealed class UndoRedoService
{
    private const int MaxDepth = 30;
    private const int SessionGapMs = 2000;

    private readonly Stack<PlistNode> _undo = new();
    private readonly Stack<PlistNode> _redo = new();
    private PlistNode? _baseline;       // 上一次稳定状态的快照
    private bool _pendingCapture;       // 本次编辑会话是否尚未捕获 baseline
    private long _lastEditMs;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    /// <summary>载入新文档或保存/撤销后调用：以当前状态重设基线，开启新一轮编辑会话。</summary>
    public void Commit(PlistDocument doc)
    {
        _baseline = doc.Root.Clone();
        _pendingCapture = true;
        _lastEditMs = 0;
    }

    /// <summary>文档被编辑时调用（逐字符也会触发，本服务自动合并为一次撤销步骤）。</summary>
    public void MarkDirty(PlistDocument doc)
    {
        long now = Environment.TickCount64;
        // 新会话判定：首次编辑，或距上次编辑超过间隔
        bool newSession = _pendingCapture || (now - _lastEditMs >= SessionGapMs);
        if (newSession && _baseline is not null)
        {
            // 把"本次会话编辑前"的稳定状态压入撤销栈
            _undo.Push(_baseline);
            while (_undo.Count > MaxDepth) TrimOldest(_undo);
            _redo.Clear();
        }
        // 关键：每次编辑后都把基线推进到当前状态，作为下次会话的"编辑前状态"。
        // 若只在会话开始时更新，第二次会话会错误地恢复到最初状态。
        _baseline = doc.Root.Clone();
        _pendingCapture = false;
        _lastEditMs = now;
    }

    /// <summary>撤销：返回恢复后的状态描述；栈空返回 null。</summary>
    public string? Undo(PlistDocument doc)
    {
        if (_undo.Count == 0) return null;
        _redo.Push(doc.Root.Clone());
        var state = _undo.Pop();
        RestoreInto(state, doc.Root);
        Commit(doc);
        return $"已撤销（还可撤销 {_undo.Count} 步）";
    }

    /// <summary>重做：返回恢复后的状态描述；栈空返回 null。</summary>
    public string? Redo(PlistDocument doc)
    {
        if (_redo.Count == 0) return null;
        _undo.Push(doc.Root.Clone());
        var state = _redo.Pop();
        RestoreInto(state, doc.Root);
        Commit(doc);
        return $"已重做（可撤销 {_undo.Count} 步）";
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _baseline = null;
        _pendingCapture = false;
    }

    /// <summary>把快照内容灌回现有 Root（保持引用），让已缓存节点的页面可重绑。</summary>
    private static void RestoreInto(PlistNode src, PlistNode dst)
    {
        dst.Key = src.Key;
        dst.Kind = src.Kind;
        dst.Scalar = src.Scalar;
        dst.Comment = src.Comment;
        dst.IsExpanded = src.IsExpanded;
        dst.Children.Clear();
        foreach (var child in src.Children)
            dst.Children.Add(child.Clone());
    }

    private static void TrimOldest(Stack<PlistNode> stack)
    {
        var items = stack.ToArray(); // 栈顶 -> 栈底（items[0] 最新）
        stack.Clear();
        // 只保留最新的 MaxDepth 项，且必须逆序压回：
        // Stack.Push 把新元素放到栈顶，若正序压 items[0..N]，items[0] 会沉到栈底，
        // 导致下次 Undo 弹出的是最旧状态（撤销顺序颠倒）。逆序压回才能让最新仍在栈顶。
        int keep = Math.Min(MaxDepth, items.Length);
        for (int i = keep - 1; i >= 0; i--)
            stack.Push(items[i]);
    }
}
