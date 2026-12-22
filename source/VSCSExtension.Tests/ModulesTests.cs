using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using VSCSExtension.Core;

namespace VSCSExtension.Tests;

/// <summary>The modules are created, then started, in the order they're registered.</summary>
public sealed class ModulesTests
{
    sealed class Log : List<string>;

    sealed class Subscriber : IDisposable
    {
        public Subscriber(Log log) => log.Add("create subscriber");

        public void Dispose()
        {
        }
    }

    sealed class Adapter : IStartable
    {
        readonly Log _log;

        public Adapter(Log log)
        {
            _log = log;
            log.Add("create adapter");
        }

        public void Start() => _log.Add("start adapter");
    }

    sealed class Timer : IStartable
    {
        readonly Log _log;

        public Timer(Log log)
        {
            _log = log;
            log.Add("create timer");
        }

        public void Start() => _log.Add("start timer");
    }

    [Fact]
    public void EveryModuleIsCreated_BeforeAnyStarts_SoTheyHearTheFirstMessages()
    {
        var log = new Log();
        using var services = new ServiceCollection()
            .AddSingleton(log)
            .AddModule<Timer>()
            .AddModule<Subscriber>()
            .AddModule<Adapter>()
            .BuildServiceProvider();

        services.StartModules();

        log.ShouldBe(["create timer", "create subscriber", "create adapter", "start timer", "start adapter"]);
    }
}
