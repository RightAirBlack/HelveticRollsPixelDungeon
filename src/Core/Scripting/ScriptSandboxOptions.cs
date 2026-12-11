using Jint;

namespace HelveticRolls.Core.Scripting;

public sealed record ScriptSandboxOptions
{
    public TimeSpan TimeoutInterval { get; init; } = TimeSpan.FromMilliseconds(250);
    public int MaxStatements { get; init; } = 50_000;
    public int RecursionDepth { get; init; } = 64;
    public long MemoryLimitBytes { get; init; } = 16_777_216;
    public bool StrictThrowOnError { get; init; }

    internal Engine CreateEngine()
    {
        if (TimeoutInterval <= TimeSpan.Zero || MaxStatements < 1 || RecursionDepth < 1 || MemoryLimitBytes < 1)
            throw new ArgumentOutOfRangeException(nameof(ScriptSandboxOptions));
        // 每次脚本入口均受 Jint 的执行预算约束。桥接只使用原生 JS 函数和值，关闭 CLR 包装。
        return new Engine(o =>
        {
            o.Strict(true).TimeoutInterval(TimeoutInterval).MaxStatements(MaxStatements)
                .LimitRecursion(RecursionDepth).LimitMemory(MemoryLimitBytes);
            o.Interop.Enabled = false;
            // 游戏线程不能挂起；正则匹配的独立超时也跟随脚本预算。
            o.AgentCanSuspend = false;
            o.Constraints.RegexTimeout = TimeoutInterval;
            o.Constraints.MaxArraySize = (uint)Math.Min(uint.MaxValue, MemoryLimitBytes / 8);
        });
    }
}

public sealed record ScriptDiagnostic(string ModId, string ScriptPath, string Operation, string ExceptionType,
    string Message, string? BehaviorId = null, string? HookName = null);
