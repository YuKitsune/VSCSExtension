using Shouldly;
using VSCSExtension.Core.Radio;

namespace VSCSExtension.Tests;

public class SingleFrequencyTransmissionTests
{
    readonly FakeSwitchboard _radio = new();
    readonly SingleFrequencyTransmission _transmission = new();

    public SingleFrequencyTransmissionTests()
    {
        _radio.Add("BIK", isTransmitOn: true);
        _radio.Add("ELW", isTransmitOn: true);
        _radio.Add("ASP", isTransmitOn: false);
        _radio.Add("GUARD", isTransmitOn: false);
    }

    [Fact]
    public void Begin_TransmitsOnThatFrequencyAlone_InOneChange()
    {
        _transmission.Begin(_radio, "ASP");

        _transmission.FrequencyId.ShouldBe("ASP");
        _radio.TransmittingFrequencies.ShouldBe(["ASP"]);
        _radio.IsKeyed.ShouldBeTrue();
        _radio.Switches.ShouldBe(["ASP"]);
    }

    [Fact]
    public void End_GivesBackTheTxThereWas()
    {
        _transmission.Begin(_radio, "GUARD");
        _transmission.End(_radio, "GUARD");

        _transmission.FrequencyId.ShouldBeNull();
        _radio.IsKeyed.ShouldBeFalse();
        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
        _radio.Switches.ShouldBe(["GUARD", "BIK ELW"]);
    }

    [Fact]
    public void End_OnAnotherFrequency_ChangesNothing()
    {
        _transmission.Begin(_radio, "ASP");

        _transmission.End(_radio, "BIK");

        _transmission.FrequencyId.ShouldBe("ASP");
        _radio.IsKeyed.ShouldBeTrue();
        _radio.TransmittingFrequencies.ShouldBe(["ASP"]);
    }

    [Fact]
    public void End_OnAFrequencyThatHadTx_KeepsIt()
    {
        _transmission.Begin(_radio, "ELW");
        _radio.TransmittingFrequencies.ShouldBe(["ELW"]);

        _transmission.End(_radio, "ELW");

        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void End_WithNoTxBefore_LeavesNone()
    {
        _radio.SwitchTransmit([]);
        _radio.Switches.Clear();

        _transmission.Begin(_radio, "ASP");
        _transmission.End(_radio, "ASP");

        _radio.TransmittingFrequencies.ShouldBeEmpty();
    }

    [Fact]
    public void End_WhileAPttKeyIsDown_WaitsForTheTransmissionToBeOver()
    {
        _transmission.Begin(_radio, "ASP");
        _radio.IsKeyDown = true;

        _transmission.End(_radio, "ASP");
        _radio.IsKeyed.ShouldBeFalse();
        _radio.TransmittingFrequencies.ShouldBe(["ASP"]);

        _transmission.OnTransmittingChanged(_radio, isTransmitting: true);
        _radio.TransmittingFrequencies.ShouldBe(["ASP"]);

        _radio.IsKeyDown = false;
        _transmission.OnTransmittingChanged(_radio, isTransmitting: false);
        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void TheRadioUnkeying_BeforeTheEnd_GivesNothingBack()
    {
        _transmission.Begin(_radio, "ASP");

        _transmission.OnTransmittingChanged(_radio, isTransmitting: false);

        _radio.TransmittingFrequencies.ShouldBe(["ASP"]);
    }

    [Fact]
    public void Begin_IsRefused_WhileTransmitting()
    {
        _radio.IsKeyDown = true;

        Should.Throw<InvalidOperationException>(() => _transmission.Begin(_radio, "ASP")).Message
            .ShouldBe("Already transmitting");
        _transmission.FrequencyId.ShouldBeNull();
        _radio.Switches.ShouldBeEmpty();
    }

    [Fact]
    public void Begin_IsRefused_WhenTheControllerCannotTransmit()
    {
        _radio.CannotTransmitReason = "Observers cannot transmit";

        Should.Throw<InvalidOperationException>(() => _transmission.Begin(_radio, "ASP")).Message
            .ShouldBe("Observers cannot transmit");
        _radio.Switches.ShouldBeEmpty();
        _radio.IsKeyed.ShouldBeFalse();
    }

    [Fact]
    public void Begin_OnAnother_WhileOneIsOn_IsRefused()
    {
        _transmission.Begin(_radio, "ASP");

        Should.Throw<InvalidOperationException>(() => _transmission.Begin(_radio, "BIK"));
        _transmission.FrequencyId.ShouldBe("ASP");
        _radio.TransmittingFrequencies.ShouldBe(["ASP"]);
    }

    [Fact]
    public void Begin_OnTheSame_WhileItIsOn_ChangesNothing()
    {
        _transmission.Begin(_radio, "ASP");
        _transmission.Begin(_radio, "ASP");

        _radio.Switches.ShouldBe(["ASP"]);
    }

    [Fact]
    public void Begin_WhenTheSwitchFails_BeginsNothing()
    {
        Should.Throw<KeyNotFoundException>(() => _transmission.Begin(_radio, "UNICOM"));

        _transmission.FrequencyId.ShouldBeNull();
        _radio.IsKeyed.ShouldBeFalse();
        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);

        _transmission.Begin(_radio, "ASP");
        _transmission.FrequencyId.ShouldBe("ASP");
    }

    [Fact]
    public void Begin_WhenKeyingFails_GivesTheTxBack()
    {
        _radio.ShouldFailKeying = true;

        Should.Throw<InvalidOperationException>(() => _transmission.Begin(_radio, "ASP"));

        _transmission.FrequencyId.ShouldBeNull();
        _radio.IsKeyed.ShouldBeFalse();
        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void End_AfterTxWasTurnedOnElsewhere_LeavesIt()
    {
        _transmission.Begin(_radio, "ASP");
        _radio.SetTransmit("BIK", true);

        _transmission.End(_radio, "ASP");

        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ASP"]);
    }

    [Fact]
    public void End_GivesBackOnlyFrequenciesStillThere()
    {
        _transmission.Begin(_radio, "ASP");
        _radio.Remove("ELW");

        _transmission.End(_radio, "ASP");

        _radio.TransmittingFrequencies.ShouldBe(["BIK"]);
    }

    [Fact]
    public void End_AfterItsFrequencyWasRemoved_StillGivesBack()
    {
        _transmission.Begin(_radio, "GUARD");
        _radio.Remove("GUARD");

        _transmission.End(_radio, "GUARD");

        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void BegunAgain_BeforeTheTxCameBack_StillGivesBackTheFirst()
    {
        _transmission.Begin(_radio, "ASP");
        _radio.IsKeyDown = true;
        _transmission.End(_radio, "ASP");

        // The key is up, but the radio's thread has not heard of it yet
        _radio.IsKeyDown = false;
        _transmission.Begin(_radio, "GUARD");
        _transmission.End(_radio, "GUARD");

        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void End_WithNoneBegun_ChangesNothing()
    {
        _transmission.End(_radio, "ASP");
        _transmission.OnTransmittingChanged(_radio, isTransmitting: false);

        _radio.Switches.ShouldBeEmpty();
        _radio.KeyedChanges.ShouldBeEmpty();
    }

    [Fact]
    public void Stop_EndsAndGivesBackAtOnce_EvenWhileAPttKeyIsDown()
    {
        _transmission.Begin(_radio, "ASP");
        _radio.IsKeyDown = true;

        _transmission.Stop(_radio);

        _transmission.FrequencyId.ShouldBeNull();
        _radio.IsKeyed.ShouldBeFalse();
        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    [Fact]
    public void Stop_AfterAnEndWhileAPttKeyIsDown_GivesBack()
    {
        _transmission.Begin(_radio, "ASP");
        _radio.IsKeyDown = true;
        _transmission.End(_radio, "ASP");

        _transmission.Stop(_radio);

        _radio.TransmittingFrequencies.ShouldBe(["BIK", "ELW"]);
    }

    // The radio: frequencies in the VSCS's order
    sealed class FakeSwitchboard : IRadioSwitchboard
    {
        readonly List<(string Id, bool IsTransmitOn)> _frequencies = [];

        public List<string> Switches { get; } = [];
        public List<bool> KeyedChanges { get; } = [];
        public bool IsKeyed { get; private set; }
        public bool IsKeyDown { get; set; }
        public bool ShouldFailKeying { get; set; }
        public string? CannotTransmitReason { get; set; }

        public IReadOnlyList<string> Frequencies => _frequencies.Select(f => f.Id).ToList();

        public IReadOnlyList<string> TransmittingFrequencies =>
            _frequencies.Where(f => f.IsTransmitOn).Select(f => f.Id).ToList();

        public bool IsTransmitting => IsKeyed || IsKeyDown;

        public void Add(string id, bool isTransmitOn) => _frequencies.Add((id, isTransmitOn));

        public void Remove(string id) => _frequencies.RemoveAll(f => f.Id == id);

        public void SetTransmit(string id, bool isTransmitOn)
        {
            var index = _frequencies.FindIndex(f => f.Id == id);
            _frequencies[index] = (id, isTransmitOn);
        }

        public bool IsTransmitOn(string frequencyId) => _frequencies.Any(f => f.Id == frequencyId && f.IsTransmitOn);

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

        public void SetKeyed(bool isKeyed)
        {
            if (isKeyed && ShouldFailKeying)
                throw new InvalidOperationException("This version of vatSys does not let the VSCS transmit");

            IsKeyed = isKeyed;
            KeyedChanges.Add(isKeyed);
        }
    }
}
