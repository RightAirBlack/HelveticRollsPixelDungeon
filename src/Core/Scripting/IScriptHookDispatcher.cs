namespace HelveticRolls.Core.Scripting;

public interface IScriptHookDispatcher
{
    void DispatchBeforeDamage(DamageInterceptDto ctx);
    void DispatchBeforeTurn(TurnInterceptDto ctx);
    void DispatchBeforeItemUse(ItemUseInterceptDto ctx);
}

public sealed class NullScriptHookDispatcher : IScriptHookDispatcher
{
    public static NullScriptHookDispatcher Instance { get; } = new();
    private NullScriptHookDispatcher() { }
    public void DispatchBeforeDamage(DamageInterceptDto ctx) { }
    public void DispatchBeforeTurn(TurnInterceptDto ctx) { }
    public void DispatchBeforeItemUse(ItemUseInterceptDto ctx) { }
}
