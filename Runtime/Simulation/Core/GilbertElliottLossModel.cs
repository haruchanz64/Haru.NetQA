using System;

namespace NetQAToolkit.Simulation.Core
{
    /// <summary>
    /// Two-state Gilbert-Elliott Markov chain modeling realistic Wi-Fi and mobile burst packet loss.
    /// </summary>
    public sealed class GilbertElliottLossModel
    {
        private bool _inBadState;

        /// <summary>Gets whether the Markov chain is currently in the high-loss Bad state.</summary>
        public bool IsInBadState => _inBadState;

        /// <summary>Resets the Markov chain back to the Good state.</summary>
        public void Reset()
        {
            _inBadState = false;
        }

        /// <summary>
        /// Advances the Markov chain by one packet step and evaluates whether the packet is dropped.
        /// </summary>
        /// <param name="rng">Random number generator used for state transitions and loss rolls.</param>
        /// <param name="goodToBadProb">Probability in [0, 1] of transitioning from Good to Bad on this packet.</param>
        /// <param name="badToGoodProb">Probability in [0, 1] of recovering from Bad to Good on this packet.</param>
        /// <param name="lossInGood">Packet drop probability in [0, 1] while in the Good state.</param>
        /// <param name="lossInBad">Packet drop probability in [0, 1] while in the Bad state.</param>
        /// <returns><c>true</c> if the packet should be dropped; otherwise <c>false</c>.</returns>
        public bool ShouldDrop(
            Random rng,
            float goodToBadProb,
            float badToGoodProb,
            float lossInGood,
            float lossInBad)
        {
            if (rng == null)
            {
                throw new ArgumentNullException(nameof(rng));
            }

            double transitionRoll = rng.NextDouble();
            if (!_inBadState)
            {
                if (transitionRoll < goodToBadProb)
                {
                    _inBadState = true;
                }
            }
            else
            {
                if (transitionRoll < badToGoodProb)
                {
                    _inBadState = false;
                }
            }

            float dropProbability = _inBadState ? lossInBad : lossInGood;
            return rng.NextDouble() < dropProbability;
        }

        /// <summary>
        /// Computes the theoretical steady-state packet loss fraction in [0, 1] for a two-state Gilbert-Elliott chain.
        /// </summary>
        /// <param name="goodToBadProb">Good-to-Bad transition probability (p), clamped to [0, 1].</param>
        /// <param name="badToGoodProb">Bad-to-Good recovery probability (r), clamped to [0, 1].</param>
        /// <param name="lossInGood">Drop probability while in the Good state, clamped to [0, 1].</param>
        /// <param name="lossInBad">Drop probability while in the Bad state, clamped to [0, 1].</param>
        /// <returns>Expected long-run fraction of dropped packets in [0, 1].</returns>
        public static float ComputeSteadyStateLossRate(
            float goodToBadProb,
            float badToGoodProb,
            float lossInGood,
            float lossInBad)
        {
            float p = Math.Clamp(goodToBadProb, 0f, 1f);
            float r = Math.Clamp(badToGoodProb, 0f, 1f);
            float lg = Math.Clamp(lossInGood, 0f, 1f);
            float lb = Math.Clamp(lossInBad, 0f, 1f);

            float denom = p + r;
            if (denom <= 1e-6f)
            {
                return lg;
            }

            float piGood = r / denom;
            float piBad = p / denom;
            return (piGood * lg) + (piBad * lb);
        }
    }
}
