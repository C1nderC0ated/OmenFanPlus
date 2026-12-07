using System;

namespace OmenFanPlus.Lib
{
    internal enum GateState
    {
        /// <summary>The cheaper read is still being compared with the proven one, which stays in use.</summary>
        Checking,

        /// <summary>The cheaper read has agreed often enough and is used on its own.</summary>
        Trusted,

        /// <summary>The cheaper read didn't agree; the proven read stays in use for the rest of the session.</summary>
        Rejected,
    }

    /// <summary>
    /// Decides when a cheaper way of reading a temperature may stand in for the proven one: only after the two
    /// have agreed several times, and no longer once the cheaper one keeps failing. Pure logic: nothing here
    /// touches the hardware.
    /// </summary>
    internal sealed class AgreementGate
    {
        private readonly int _agreementsNeeded;
        private readonly int _maxComparisons;
        private readonly float _tolerance;
        private readonly int _maxFailures;
        private readonly int _maxRelapses;
        private int _agreements;
        private int _comparisons;
        private int _failures;
        private int _relapses;

        /// <param name="agreementsNeeded">Pairs of readings that must agree before the cheaper read is trusted.</param>
        /// <param name="maxComparisons">Pairs to try before giving up for good.</param>
        /// <param name="tolerance">How far apart, in °C, two readings of a pair may be and still agree.</param>
        /// <param name="maxFailures">Failed reads in a row, once trusted, after which the comparing starts again.</param>
        /// <param name="maxRelapses">How often the comparing may start again before the cheaper read is given up for good.</param>
        public AgreementGate(int agreementsNeeded, int maxComparisons, float tolerance, int maxFailures, int maxRelapses)
        {
            if (agreementsNeeded < 1)
                throw new ArgumentOutOfRangeException(nameof(agreementsNeeded));
            if (maxComparisons < agreementsNeeded)
                throw new ArgumentOutOfRangeException(nameof(maxComparisons));
            if (!(tolerance >= 0))
                throw new ArgumentOutOfRangeException(nameof(tolerance));
            if (maxFailures < 1)
                throw new ArgumentOutOfRangeException(nameof(maxFailures));
            if (maxRelapses < 0)
                throw new ArgumentOutOfRangeException(nameof(maxRelapses));

            _agreementsNeeded = agreementsNeeded;
            _maxComparisons = maxComparisons;
            _tolerance = tolerance;
            _maxFailures = maxFailures;
            _maxRelapses = maxRelapses;
        }

        public GateState State { get; private set; } = GateState.Checking;

        /// <summary>
        /// While checking: one pair of readings taken together. A cheaper read that gave nothing counts as a
        /// pair that didn't agree. Returns the state after it.
        /// </summary>
        public GateState Compare(float? candidate, float reference)
        {
            if (State != GateState.Checking)
                return State;

            _comparisons++;
            // NaN on either side compares false, so it never counts as agreement.
            if (candidate is float value && Math.Abs(value - reference) <= _tolerance)
                _agreements++;

            if (_agreements >= _agreementsNeeded)
            {
                State = GateState.Trusted;
                _failures = 0;
            }
            else if (_comparisons >= _maxComparisons)
            {
                State = GateState.Rejected;
            }

            return State;
        }

        /// <summary>
        /// While trusted: whether a read on its own gave a value. After enough failures in a row the comparing
        /// starts again, a limited number of times. Returns the state after it.
        /// </summary>
        public GateState Report(bool succeeded)
        {
            if (State != GateState.Trusted)
                return State;

            if (succeeded)
            {
                _failures = 0;
            }
            else if (++_failures >= _maxFailures)
            {
                _agreements = 0;
                _comparisons = 0;
                _failures = 0;
                State = ++_relapses > _maxRelapses ? GateState.Rejected : GateState.Checking;
            }

            return State;
        }
    }
}
