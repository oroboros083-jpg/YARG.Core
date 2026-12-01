using System.Collections.Generic;

namespace YARG.Core.Engine.Drums
{
    /// <summary>
    /// A fruit fly that plays as the song runs: the drum engine asks it for the strikes it has made up to the engine's time.
    /// The fly's brain is too large for YARG.Core to step itself, so the game supplies it.
    /// </summary>
    public interface IFlyStrikes
    {
        /// <summary>
        /// The engine went back to its start. The fly forgets the strikes it has not handed over and plays on from the next time it is asked about.
        /// </summary>
        void Restart();

        /// <summary>
        /// Hands over the fly's next strike at or before <paramref name="time"/> (seconds of song), as an index into <see cref="FlyTake.PadNames"/>.
        /// </summary>
        bool TryNext(double time, out int pad);

        /// <summary>
        /// Adds to <paramref name="times"/> the time of every strike the fly has made and not handed over, up to <paramref name="upTo"/>, so the engine can judge each at its own time and not at the end of a frame.
        /// </summary>
        void PendingTimes(double upTo, List<double> times);
    }
}
