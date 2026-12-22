using Shouldly;
using VSCSExtension.Core.Radio;

namespace VSCSExtension.Tests;

public class HoldTransmitTests
{
    readonly FakeSwitchboard _radio = new();
    readonly HoldTransmit _hold = new();

    public HoldTransmitTests()
    {
        _radio.Add("BIK", transmit: true);
        _radio.Add("ELW", transmit: true);
        _radio.Add("ASP", transmit: false);
        _radio.Add("guard", transmit: false);
    }

    [Fact]
    public void Press_TransmitsOnThatFrequencyAlone_InOneChange()
    {
        _hold.Press(_radio, "ASP");

        _hold.Held.ShouldBe("ASP");
        _radio.TransmittingFrequencies.ShouldBe(["ASP"]);
        _radio.Keyed.ShouldBeTrue();
        _radio.Switches.ShouldBe(["ASP"]);
    }

    [Fact]
    public void Press_OnGuard_TransmitsThereAlone()
    {
        _hold.Press(_radio, "guard");

        _radio.TransmittingFrequencies.ShouldBe(["guard"]);
        _radio.Keyed.ShouldBeTrue();
    }

    [Fact]
    public void Release_GivesBackTheTxThereWas()
    {
        _hold.Press(_radio, "guard");
        _hold.Release(_radio);

        _hold.Held.ShouldBeNull();
        _radio.Keyed.ShouldBeFalse();
        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
        _radio.Switches.ShouldBe(["guard", "BIK ELW"]);
    }

    [Fact]
    public void Release_AHeldFrequencyThatHadTx_KeepsIt()
    {
        _hold.Press(_radio, "ELW");
        _radio.TransmittingFrequencies.ShouldBe(["ELW"]);

        _hold.Release(_radio);

        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void Release_WithNoTxBefore_LeavesNone()
    {
        _radio.SwitchTransmit([]);
        _radio.Switches.Clear();

        _hold.Press(_radio, "ASP");
        _hold.Release(_radio);

        _radio.TransmittingFrequencies.ShouldBeEmpty();
    }

    [Fact]
    public void Release_WhileAPttKeyIsDown_WaitsForTheTransmissionToEnd()
    {
        _hold.Press(_radio, "ASP");
        _radio.KeyDown = true;

        _hold.Release(_radio);
        _radio.Keyed.ShouldBeFalse();
        _radio.TransmittingFrequencies.ShouldBe(["ASP"]);

        _hold.TransmittingChanged(_radio, true);
        _radio.TransmittingFrequencies.ShouldBe(["ASP"]);

        _radio.KeyDown = false;
        _hold.TransmittingChanged(_radio, false);
        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void TransmissionEnding_WhileStillHeld_GivesNothingBack()
    {
        _hold.Press(_radio, "ASP");

        _hold.TransmittingChanged(_radio, false);

        _radio.TransmittingFrequencies.ShouldBe(["ASP"]);
    }

    [Fact]
    public void Press_IsRefused_WhileTransmitting()
    {
        _radio.KeyDown = true;

        Should.Throw<InvalidOperationException>(() => _hold.Press(_radio, "ASP")).Message
            .ShouldBe("Release push to talk first");
        _hold.Held.ShouldBeNull();
        _radio.Switches.ShouldBeEmpty();
    }

    [Fact]
    public void Press_IsRefused_WhenTheControllerCannotTransmit()
    {
        _radio.CannotTransmit = "Observers cannot transmit";

        Should.Throw<InvalidOperationException>(() => _hold.Press(_radio, "ASP")).Message
            .ShouldBe("Observers cannot transmit");
        _radio.Switches.ShouldBeEmpty();
        _radio.Keyed.ShouldBeFalse();
    }

    [Fact]
    public void Press_OnAnother_WhileOneIsHeld_IsRefused()
    {
        _hold.Press(_radio, "ASP");

        Should.Throw<InvalidOperationException>(() => _hold.Press(_radio, "BIK"));
        _hold.Held.ShouldBe("ASP");
        _radio.TransmittingFrequencies.ShouldBe(["ASP"]);
    }

    [Fact]
    public void Press_OnTheSame_WhileHeld_ChangesNothing()
    {
        _hold.Press(_radio, "ASP");
        _hold.Press(_radio, "ASP");

        _radio.Switches.ShouldBe(["ASP"]);
    }

    [Fact]
    public void Press_WhenTheSwitchFails_HoldsNothing()
    {
        Should.Throw<KeyNotFoundException>(() => _hold.Press(_radio, "unicom"));

        _hold.Held.ShouldBeNull();
        _radio.Keyed.ShouldBeFalse();
        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);

        _hold.Press(_radio, "ASP");
        _hold.Held.ShouldBe("ASP");
    }

    [Fact]
    public void Press_WhenKeyingFails_GivesTheTxBack()
    {
        _radio.FailKeying = true;

        Should.Throw<InvalidOperationException>(() => _hold.Press(_radio, "ASP"));

        _hold.Held.ShouldBeNull();
        _radio.Keyed.ShouldBeFalse();
        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void Release_AfterTxWasTurnedOnElsewhere_LeavesIt()
    {
        _hold.Press(_radio, "ASP");
        _radio.SetTransmit("BIK", true);

        _hold.Release(_radio);

        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ASP"]);
    }

    [Fact]
    public void Release_GivesBackOnlyFrequenciesStillThere()
    {
        _hold.Press(_radio, "ASP");
        _radio.Remove("ELW");

        _hold.Release(_radio);

        _radio.TransmittingFrequencies.ShouldBe(["BIK"]);
    }

    [Fact]
    public void Release_AfterTheHeldFrequencyWasRemoved_StillGivesBack()
    {
        _hold.Press(_radio, "guard");
        _radio.Remove("guard");

        _hold.Release(_radio);

        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void PressedAgain_BeforeTheTxCameBack_StillGivesBackTheFirst()
    {
        _hold.Press(_radio, "ASP");
        _radio.KeyDown = true;
        _hold.Release(_radio);

        // The key is up, but the radio's thread has not heard of it yet
        _radio.KeyDown = false;
        _hold.Press(_radio, "guard");
        _hold.Release(_radio);

        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void Release_WhenNotHeld_ChangesNothing()
    {
        _hold.Release(_radio);
        _hold.TransmittingChanged(_radio, false);

        _radio.Switches.ShouldBeEmpty();
        _radio.KeyedChanges.ShouldBeEmpty();
    }

    [Fact]
    public void Stop_LetsGoAndGivesBackAtOnce_EvenWhileAPttKeyIsDown()
    {
        _hold.Press(_radio, "ASP");
        _radio.KeyDown = true;

        _hold.Stop(_radio);

        _hold.Held.ShouldBeNull();
        _radio.Keyed.ShouldBeFalse();
        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void Stop_AfterReleaseWhileAPttKeyIsDown_GivesBack()
    {
        _hold.Press(_radio, "ASP");
        _radio.KeyDown = true;
        _hold.Release(_radio);

        _hold.Stop(_radio);

        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    // The radio: frequencies in the VSCS's order
    sealed class FakeSwitchboard : IRadioSwitchboard
    {
        readonly List<(string Id, bool Transmit)> _frequencies = [];

        public List<string> Switches { get; } = [];
        public List<bool> KeyedChanges { get; } = [];
        public bool Keyed { get; private set; }
        public bool KeyDown { get; set; }
        public bool FailKeying { get; set; }
        public string? CannotTransmit { get; set; }

        public IReadOnlyList<string> Frequencies => _frequencies.Select(f => f.Id).ToList();

        public IReadOnlyList<string> TransmittingFrequencies =>
            _frequencies.Where(f => f.Transmit).Select(f => f.Id).ToList();

        public bool Transmitting => Keyed || KeyDown;

        public void Add(string id, bool transmit) => _frequencies.Add((id, transmit));

        public void Remove(string id) => _frequencies.RemoveAll(f => f.Id == id);

        public void SetTransmit(string id, bool transmit)
        {
            var index = _frequencies.FindIndex(f => f.Id == id);
            _frequencies[index] = (id, transmit);
        }

        public bool Transmits(string frequencyId) => _frequencies.Any(f => f.Id == frequencyId && f.Transmit);

        public void SwitchTransmit(IReadOnlyCollection<string> frequencyIds)
        {
            foreach (var id in frequencyIds.Where(id => _frequencies.All(f => f.Id != id)))
            {
                throw new KeyNotFoundException($"vatSys has no frequency {id}");
            }

            for (var i = 0; i < _frequencies.Count; i++)
            {
                _frequencies[i] = (_frequencies[i].Id, frequencyIds.Contains(_frequencies[i].Id));
            }

            Switches.Add(string.Join(" ", TransmittingFrequencies));
        }

        public void SetKeyed(bool keyed)
        {
            if (keyed && FailKeying)
                throw new InvalidOperationException("This version of vatSys does not let the VSCS transmit");

            Keyed = keyed;
            KeyedChanges.Add(keyed);
        }
    }
}
