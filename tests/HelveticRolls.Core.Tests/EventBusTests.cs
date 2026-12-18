using HelveticRolls.Core.Events;

namespace HelveticRolls.Core.Tests;

public class EventBusTests
{
    [Fact]
    public void PublishUsesRuntimeTypeAndSubscriptionOrder()
    {
        IPresentationEventBus bus = new PresentationEventBus();
        List<string> received = [];
        using var first = bus.Subscribe<GameMessageEvent>(e => received.Add("1" + e.MessageKey));
        using var second = bus.Subscribe<GameMessageEvent>(e => received.Add("2" + e.MessageKey));
        using var other = bus.Subscribe<PlaySoundEvent>(_ => received.Add("wrong"));
        IPresentationEvent message = new GameMessageEvent("hello");
        Assert.Empty(bus.Publish(message));
        Assert.Equal(new[] { "1hello", "2hello" }, received);
    }

    [Fact]
    public void DuplicateCallbacksHaveIndependentIdempotentTokens()
    {
        IGameplayEventBus bus = new GameplayEventBus();
        int calls = 0;
        Action<TurnAdvancedEvent> listener = _ => calls++;
        var first = bus.Subscribe(listener);
        var second = bus.Subscribe(listener);
        bus.Publish(new TurnAdvancedEvent(1));
        Assert.Equal(2, calls);
        second.Dispose();
        second.Dispose();
        bus.Publish(new TurnAdvancedEvent(2));
        Assert.Equal(3, calls);
        first.Dispose();
        Assert.Empty(bus.Publish(new TurnAdvancedEvent(3)));
        Assert.Equal(3, calls);
    }

    [Fact]
    public void FailureIsReportedAfterRemainingSubscribersRun()
    {
        var bus = new PresentationEventBus();
        var failure = new InvalidOperationException("mod");
        int calls = 0;
        using var broken = bus.Subscribe<GameMessageEvent>(_ => throw failure);
        using var healthy = bus.Subscribe<GameMessageEvent>(_ => calls++);
        Assert.Same(failure, Assert.Single(bus.Publish(new GameMessageEvent("msg"))));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void SubscriptionChangesAffectTheNextPublication()
    {
        var bus = new GameplayEventBus();
        List<string> received = [];
        IDisposable? original = null;
        using var first = bus.Subscribe<TurnAdvancedEvent>(e =>
        {
            if (e.Turn != 1) return;
            original!.Dispose();
            bus.Subscribe<TurnAdvancedEvent>(_ => received.Add("new"));
        });
        original = bus.Subscribe<TurnAdvancedEvent>(_ => received.Add("original"));
        bus.Publish(new TurnAdvancedEvent(1));
        bus.Publish(new TurnAdvancedEvent(2));
        Assert.Equal(new[] { "original", "new" }, received);
    }
}
