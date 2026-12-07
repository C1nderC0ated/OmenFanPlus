using OmenFanPlus.Lib;
using Xunit;

namespace OmenFanPlus.Tests;

public class AgreementGateTests
{
    // The numbers the CPU package read uses: three agreements within 5 °C, at most ten tries.
    private static AgreementGate Gate(int maxRelapses = 2) =>
        new(agreementsNeeded: 3, maxComparisons: 10, tolerance: 5f, maxFailures: 3, maxRelapses: maxRelapses);

    [Fact]
    public void A_new_gate_is_checking()
    {
        Assert.Equal(GateState.Checking, Gate().State);
    }

    [Fact]
    public void The_cheaper_read_is_trusted_only_after_enough_agreements()
    {
        var gate = Gate();
        Assert.Equal(GateState.Checking, gate.Compare(60f, 60f));
        Assert.Equal(GateState.Checking, gate.Compare(61f, 63f));
        Assert.Equal(GateState.Trusted, gate.Compare(70f, 69f));
        Assert.Equal(GateState.Trusted, gate.State);
    }

    [Theory]
    [InlineData(60f, 65f, true)]      // exactly the tolerance
    [InlineData(65f, 60f, true)]
    [InlineData(60f, 65.5f, false)]
    [InlineData(66f, 60f, false)]
    public void Readings_agree_up_to_the_tolerance(float candidate, float reference, bool agrees)
    {
        var gate = new AgreementGate(agreementsNeeded: 1, maxComparisons: 5, tolerance: 5f, maxFailures: 3, maxRelapses: 0);
        Assert.Equal(agrees ? GateState.Trusted : GateState.Checking, gate.Compare(candidate, reference));
    }

    [Fact]
    public void Pairs_that_differ_do_not_count_and_do_not_undo_earlier_agreements()
    {
        var gate = Gate();
        gate.Compare(60f, 60f);
        gate.Compare(40f, 60f);     // a spike between the two reads
        gate.Compare(60f, 61f);
        Assert.Equal(GateState.Checking, gate.State);
        Assert.Equal(GateState.Trusted, gate.Compare(62f, 62f));
    }

    [Fact]
    public void A_cheaper_read_that_gave_nothing_is_a_pair_that_did_not_agree()
    {
        var gate = Gate();
        for (var i = 0; i < 9; i++)
            Assert.Equal(GateState.Checking, gate.Compare(null, 60f));
        Assert.Equal(GateState.Rejected, gate.Compare(null, 60f));
    }

    [Fact]
    public void Not_a_number_never_agrees()
    {
        var gate = new AgreementGate(agreementsNeeded: 1, maxComparisons: 3, tolerance: 5f, maxFailures: 3, maxRelapses: 0);
        Assert.Equal(GateState.Checking, gate.Compare(float.NaN, 60f));
        Assert.Equal(GateState.Checking, gate.Compare(60f, float.NaN));
        Assert.Equal(GateState.Rejected, gate.Compare(float.NaN, float.NaN));
    }

    [Fact]
    public void A_read_that_is_consistently_off_is_rejected_for_good()
    {
        var gate = Gate();
        for (var i = 0; i < 10; i++)
            gate.Compare(75f, 60f);     // e.g. a wrong TjMax: always 15 °C out
        Assert.Equal(GateState.Rejected, gate.State);

        // Nothing brings it back: not even as many agreements as would have earned trust.
        for (var i = 0; i < 3; i++)
            Assert.Equal(GateState.Rejected, gate.Compare(60f, 60f));
        Assert.Equal(GateState.Rejected, gate.Report(true));
        Assert.Equal(GateState.Rejected, gate.State);
    }

    [Fact]
    public void Two_agreements_in_ten_tries_are_not_enough()
    {
        var gate = Gate();
        gate.Compare(60f, 60f);
        gate.Compare(60f, 60f);
        for (var i = 0; i < 7; i++)
            Assert.Equal(GateState.Checking, gate.Compare(90f, 60f));
        Assert.Equal(GateState.Rejected, gate.Compare(90f, 60f));
    }

    [Fact]
    public void The_last_allowed_try_can_still_earn_trust()
    {
        var gate = Gate();
        for (var i = 0; i < 7; i++)
            gate.Compare(90f, 60f);
        gate.Compare(60f, 60f);
        gate.Compare(60f, 60f);
        Assert.Equal(GateState.Trusted, gate.Compare(60f, 60f));     // the tenth
    }

    private static AgreementGate Trusted(int maxRelapses = 2)
    {
        var gate = Gate(maxRelapses);
        for (var i = 0; i < 3; i++)
            gate.Compare(60f, 60f);
        Assert.Equal(GateState.Trusted, gate.State);
        return gate;
    }

    [Fact]
    public void Once_trusted_further_comparisons_change_nothing()
    {
        var gate = Trusted();
        Assert.Equal(GateState.Trusted, gate.Compare(10f, 90f));
        Assert.Equal(GateState.Trusted, gate.Compare(null, 90f));
    }

    [Fact]
    public void A_comparison_while_trusted_does_not_forgive_failed_reads()
    {
        var gate = Trusted();
        gate.Report(false);
        gate.Report(false);
        gate.Compare(60f, 60f);     // ignored: only reads on their own count now
        Assert.Equal(GateState.Checking, gate.Report(false));   // still the third failure in a row
    }

    [Fact]
    public void A_single_failed_read_keeps_the_trust()
    {
        var gate = Trusted();
        Assert.Equal(GateState.Trusted, gate.Report(false));
        Assert.Equal(GateState.Trusted, gate.Report(false));
        Assert.Equal(GateState.Trusted, gate.Report(true));
        // The streak starts again after a success.
        Assert.Equal(GateState.Trusted, gate.Report(false));
        Assert.Equal(GateState.Trusted, gate.Report(false));
    }

    [Fact]
    public void Failures_in_a_row_start_the_comparing_again_from_nothing()
    {
        var gate = Trusted();
        gate.Report(false);
        gate.Report(false);
        Assert.Equal(GateState.Checking, gate.Report(false));

        // It gets its ten tries afresh (the three it used before don't count against it)...
        for (var i = 0; i < 7; i++)
            Assert.Equal(GateState.Checking, gate.Compare(90f, 60f));

        // ...and has to earn all three agreements again.
        gate.Compare(60f, 60f);
        gate.Compare(60f, 60f);
        Assert.Equal(GateState.Checking, gate.State);
        Assert.Equal(GateState.Trusted, gate.Compare(60f, 60f));
    }

    [Fact]
    public void A_read_that_keeps_falling_over_is_given_up_after_the_allowed_relapses()
    {
        var gate = Trusted(maxRelapses: 2);
        for (var relapse = 1; relapse <= 2; relapse++)
        {
            gate.Report(false);
            gate.Report(false);
            Assert.Equal(GateState.Checking, gate.Report(false));
            for (var i = 0; i < 3; i++)
                gate.Compare(60f, 60f);
            Assert.Equal(GateState.Trusted, gate.State);
        }

        gate.Report(false);
        gate.Report(false);
        Assert.Equal(GateState.Rejected, gate.Report(false));
    }

    [Fact]
    public void With_no_relapses_allowed_the_first_run_of_failures_ends_it()
    {
        var gate = Trusted(maxRelapses: 0);
        gate.Report(false);
        gate.Report(false);
        Assert.Equal(GateState.Rejected, gate.Report(false));
    }

    [Fact]
    public void Reports_while_checking_are_ignored()
    {
        var gate = Gate();
        for (var i = 0; i < 20; i++)
            Assert.Equal(GateState.Checking, gate.Report(false));
        Assert.Equal(GateState.Checking, gate.Report(true));
    }

    [Theory]
    [InlineData(0, 10, 5f, 3, 2)]       // no agreement needed
    [InlineData(4, 3, 5f, 3, 2)]        // fewer tries than agreements needed
    [InlineData(3, 10, -1f, 3, 2)]
    [InlineData(3, 10, float.NaN, 3, 2)]
    [InlineData(3, 10, 5f, 0, 2)]
    [InlineData(3, 10, 5f, 3, -1)]
    public void Settings_that_make_no_sense_are_refused(int agreements, int comparisons, float tolerance, int failures, int relapses)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AgreementGate(agreements, comparisons, tolerance, failures, relapses));
    }
}
