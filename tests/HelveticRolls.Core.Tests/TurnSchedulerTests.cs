using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Events;

namespace HelveticRolls.Core.Tests;

public class TurnSchedulerTests
{
    [Fact]
    public void HeroSuspendsWorldAndEachCommandAdvancesExactlyOneHeroInterval()
    {
        var events = new GameplayEventBus();
        List<PlayerInputRequestedEvent> pauses = [];
        using var subscription = events.Subscribe<PlayerInputRequestedEvent>(pauses.Add);
        var scheduler = new TurnScheduler(events);
        var hero = new Player();
        var crab = new TimedActor("crab", 2);
        var slow = new TimedActor("slow", 0.5);
        scheduler.Add(crab);
        scheduler.Add(slow);
        scheduler.Add(hero);
        Assert.Equal(TurnState.WaitingForPlayerInput, scheduler.StepUntilPlayerTurn());
        Assert.Equal(TurnState.WaitingForPlayerInput, scheduler.StepUntilPlayerTurn());
        Assert.Empty(crab.Turns);
        Assert.Empty(slow.Turns);
        Assert.Equal(new PlayerInputRequestedEvent(hero.Id, 0), Assert.Single(pauses));
        Assert.Same(hero, scheduler.WaitingActor);

        for (int i = 1; i <= 4; i++)
        {
            var command = new WaitCommand();
            Assert.Equal(TurnState.WaitingForPlayerInput, scheduler.SubmitPlayerCommand(command));
            Assert.Same(command, hero.Commands[^1]);
            Assert.Equal(i, hero.Commands.Count);
            Assert.Equal(2 * i, crab.Turns.Count);
            Assert.Equal((i + 1) / 2, slow.Turns.Count);
            Assert.Equal(i, scheduler.Time);
            Assert.Equal(new PlayerInputRequestedEvent(hero.Id, i), pauses[^1]);
        }
        Assert.Equal(new double[] { 0, 0.5, 1, 1.5, 2, 2.5, 3, 3.5 }, crab.Turns);
        Assert.Equal(new double[] { 0, 2 }, slow.Turns);
    }

    [Fact]
    public void PostponeRekeysQueuedMonsterAndCannotShortenAnExistingDelay()
    {
        var scheduler = new TurnScheduler();
        var hero = new Player();
        var mob = new TimedActor("mob", 1);
        scheduler.Add(hero);
        scheduler.Add(mob);
        scheduler.StepUntilPlayerTurn();
        scheduler.SubmitPlayerCommand(new WaitCommand());
        Assert.Equal(1, scheduler.Time);
        mob.Postpone(2.5);
        mob.Postpone(0.25);
        Assert.Equal(3.5, mob.Time);
        for (int i = 0; i < 3; i++) scheduler.SubmitPlayerCommand(new WaitCommand());
        Assert.Equal(new double[] { 0, 3.5 }, mob.Turns);

        var newcomer = new TimedActor("new", 1);
        scheduler.Add(newcomer);
        Assert.Equal(scheduler.Time, newcomer.Time);
        Assert.True(scheduler.Remove(mob));
        scheduler.SubmitPlayerCommand(new WaitCommand());
        Assert.Equal(2, mob.Turns.Count);
        Assert.Equal(4, Assert.Single(newcomer.Turns));
    }

    [Fact]
    public void StepLimitReturnsControlAndDeadOrRemovedActorsLeaveTheQueue()
    {
        var scheduler = new TurnScheduler(maxSteps: 5);
        var broken = new TimedActor("broken", double.PositiveInfinity);
        scheduler.Add(broken);
        Assert.Equal(TurnState.StepLimitReached, scheduler.StepUntilPlayerTurn());
        Assert.Equal(5, broken.Turns.Count);
        Assert.Equal(0, scheduler.Time);
        broken.Die();
        Assert.Equal(TurnState.NoActors, scheduler.StepUntilPlayerTurn());
        Assert.False(scheduler.Remove(broken));
        var hero = new Player();
        scheduler.Add(hero);
        Assert.Equal(TurnState.WaitingForPlayerInput, scheduler.StepUntilPlayerTurn());
        scheduler.EndGame();
        Assert.Null(scheduler.WaitingActor);
        Assert.Equal(TurnState.GameOver, scheduler.StepUntilPlayerTurn());
        Assert.Throws<InvalidOperationException>(() => scheduler.SubmitPlayerCommand(new WaitCommand()));
    }

    private sealed class TimedActor(string id, double speed) : Actor(id)
    {
        public List<double> Turns { get; } = [];
        public void Die() => IsAlive = false;
        public override ActorActResult Act(TurnContext context)
        {
            Assert.Null(context.PlayerCommand);
            Turns.Add(context.Scheduler.Time);
            Spend(1.0 / speed);
            return ActorActResult.Acted;
        }
    }

    private sealed class Player() : Actor("hero", priority: 1)
    {
        public List<IGameCommand> Commands { get; } = [];
        public override ActorActResult Act(TurnContext context)
        {
            if (context.PlayerCommand == null) return ActorActResult.WaitingForPlayerInput;
            Commands.Add(context.PlayerCommand);
            Spend(1);
            return ActorActResult.Acted;
        }
    }
}
