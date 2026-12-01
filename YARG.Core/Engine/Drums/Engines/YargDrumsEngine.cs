using System;
using System.Collections.Generic;
using YARG.Core.Chart;
using YARG.Core.Input;
using YARG.Core.Logging;

namespace YARG.Core.Engine.Drums.Engines
{
    public class YargDrumsEngine : DrumsEngine
    {
        public YargDrumsEngine(InstrumentDifficulty<DrumNote> chart, SyncTrack syncTrack,
            DrumsEngineParameters engineParameters, bool isBot, bool isMidiDrumsInput)
            : base(chart, syncTrack, engineParameters, isBot, isMidiDrumsInput)
        {
        }

        protected override void MutateStateWithInput(GameInput gameInput)
        {
            // Do not use gameInput.Button here!
            // Drum inputs are handled as axes, not buttons, for velocity support.
            // Every button release has its gameInput.Axis set to 0, so this works safely.
            if (gameInput.Axis > 0)
            {
                if (IsMidiDrumsInput)
                {
                    var eliteDrumsAction = gameInput.GetAction<EliteDrumsAction>();
                    Action = ConvertMidiDrumsInput(eliteDrumsAction, Chart.Instrument);
                    PadHit = Action is null ? null : ConvertInputToPad(EngineParameters.Mode, Action.Value);
                }
                else
                {
                    Action = gameInput.GetAction<DrumsAction>();
                    PadHit = ConvertInputToPad(EngineParameters.Mode, gameInput.GetAction<DrumsAction>());
                }
                HitVelocity = gameInput.Axis;

                if (PadHit != null)
                {
                    SubmitLaneNote((int) PadHit);
                }
            }
        }

        private DrumsAction? ConvertMidiDrumsInput(EliteDrumsAction action, Instrument target)
        {
            if (target is Instrument.FourLaneDrums or Instrument.ProDrums)
            {
                return action switch
                {
                    EliteDrumsAction.Kick => DrumsAction.Kick,
                    EliteDrumsAction.FourLaneRedDrum => DrumsAction.Drum1,
                    EliteDrumsAction.FourLaneYellowDrum => DrumsAction.Drum2,
                    EliteDrumsAction.FourLaneBlueDrum => DrumsAction.Drum3,
                    EliteDrumsAction.FourLaneGreenDrum => DrumsAction.Drum4,
                    EliteDrumsAction.FourLaneYellowCymbal => DrumsAction.Cymbal1,
                    EliteDrumsAction.FourLaneBlueCymbal => DrumsAction.Cymbal2,
                    EliteDrumsAction.FourLaneGreenCymbal => DrumsAction.Cymbal3,
                    _ => null
                };
            }

            if (target is Instrument.FiveLaneDrums)
            {
                return action switch
                {
                    EliteDrumsAction.Kick => DrumsAction.Kick,
                    EliteDrumsAction.FiveLaneRedDrum => DrumsAction.Drum1,
                    EliteDrumsAction.FiveLaneYellowCymbal => DrumsAction.Cymbal1,
                    EliteDrumsAction.FiveLaneBlueDrum => DrumsAction.Drum3,
                    EliteDrumsAction.FiveLaneOrangeCymbal => DrumsAction.Cymbal2,
                    EliteDrumsAction.FiveLaneGreenDrum => DrumsAction.Drum4,
                    _ => null
                };
            }

            return null;
        }

        protected override void UpdateHitLogic(double time)
        {
            // Update bot (will return if not enabled)
            UpdateBot(time);

            // Only check hit if there are notes left
            if (NoteIndex < Notes.Count)
            {
                CheckForNoteHit();
            }
            else if (Action is { } padAction)
            {
                OnPadHit?.Invoke(padAction, false, false, false, DrumNoteType.Neutral, HitVelocity.GetValueOrDefault(0));
                ResetPadState();
            }
        }

        protected override void CheckForNoteHit()
        {
            for (int i = NoteIndex; i < Notes.Count; i++)
            {
                bool isFirstNoteInWindow = i == NoteIndex;
                bool stopSkipping = false;

                var parentNote = Notes[i];

                // For drums, each note in the chord are treated separately
                foreach (var note in parentNote.AllNotes)
                {
                    // Miss out the back end
                    if (!IsNoteInWindow(note, out bool missed))
                    {
                        // You can't skip ahead if the note is not in the hit window to begin with
                        stopSkipping = true;

                        if (isFirstNoteInWindow && missed)
                        {
                            // If one of the notes in the chord was missed out the back end,
                            // that means all of them would miss.
                            foreach (var missedNote in parentNote.AllNotes)
                            {
                                // Intercept missed note while lane phrase is active and missed note is in forgiveness window
                                if (AutohitNoteFromLane(missedNote))
                                {
                                    continue;
                                }

                                // Allow drummers to skip SP activation notes without being penalized.
                                if (missedNote.IsStarPowerActivator && CanStarPowerActivate)
                                {
                                    HitNote(missedNote, true);
                                    continue;
                                }
                                MissNote(missedNote);
                            }
                        }

                        break;
                    }

                    // Hit note
                    if (CanNoteBeHit(note))
                    {
                        bool awardVelocityBonus = ApplyVelocity(note);

                        // TODO - Deadly Dynamics modifier check on awardVelocityBonus

                        HitNote(note);
                        OnPadHit?.Invoke(Action!.Value, true, awardVelocityBonus, false, note.Type, HitVelocity.GetValueOrDefault(0));

                        if (awardVelocityBonus)
                        {
                            const int velocityBonus = POINTS_PER_NOTE / 2;
                            AddScore(velocityBonus);
                            EngineStats.DynamicsBonus += velocityBonus;
                            YargLogger.LogFormatTrace("Velocity bonus of {0} points was awarded to a note at tick {1}.", velocityBonus, note.Tick);

                            if(note.IsAccent)
                            {
                                EngineStats.AccentsHit++;
                            }
                            else if(note.IsGhost)
                            {
                                EngineStats.GhostsHit++;
                            }
                        }

                        ResetPadState();

                        // You can't hit more than one note with the same input
                        stopSkipping = true;
                        break;
                    }
                    else
                    {
                        //YargLogger.LogFormatDebug("Cant hit note (Index: {0}) at {1}.", i, CurrentTime);
                    }
                }

                if (stopSkipping)
                {
                    break;
                }
            }

            // If no note was hit but the user hit a pad, then over hit
            if (PadHit != null)
            {
                OnPadHit?.Invoke(Action!.Value, false, false, ActiveLaneIncludesNote((int) PadHit), DrumNoteType.Neutral, HitVelocity.GetValueOrDefault(0));
                Overhit();
                ResetPadState();
            }
        }

        protected override bool CanNoteBeHit(DrumNote note)
        {
            return note.Pad == PadHit || (PadHit != null && note.Pad == (int) FourLaneDrumPad.Wildcard);
    }

        /// <summary>
        /// When set on a bot engine, the bot replays this fruit fly's take instead of hitting the chart perfectly.
        /// </summary>
        public FlyTake? FlyTake { get; set; }

        /// <summary>
        /// When set on a bot engine, the bot plays the strikes this fruit fly makes as the song runs. It takes the place of <see cref="FlyTake"/>.
        /// </summary>
        public IFlyStrikes? FlyStrikes { get; set; }

        private int _flyStrikeIndex;
        private readonly List<double> _flyStrikeTimes = new();

        // A frame at 60 fps is 17 ms of a hit window some 140 ms wide, so a strike judged at the frame's end can miss a note it was in time for. Each strike gets an update of its own.
        protected override void GenerateQueuedUpdates(double nextTime)
        {
            base.GenerateQueuedUpdates(nextTime);
            if (!IsBot)
            {
                return;
            }

            _flyStrikeTimes.Clear();
            if (FlyStrikes is { } fly)
            {
                fly.PendingTimes(nextTime, _flyStrikeTimes);
            }
            else if (FlyTake is { } take)
            {
                for (int i = _flyStrikeIndex; i < take.Strikes.Count && take.Strikes[i].Time <= nextTime; i++)
                {
                    _flyStrikeTimes.Add(take.Strikes[i].Time);
                }
            }

            foreach (double time in _flyStrikeTimes)
            {
                if (time > CurrentTime)
                {
                    QueueUpdateTime(time, "Fly Strike");
                }
            }
        }

        public override void Reset(bool keepCurrentButtons = false)
        {
            _flyStrikeIndex = 0;
            FlyStrikes?.Restart();
            base.Reset(keepCurrentButtons);
        }

        protected override void UpdateBot(double time)
        {
            if (IsBot && FlyStrikes is { } fly)
            {
                while (fly.TryNext(time, out int flyPad))
                {
                    StrikeAsFly(flyPad);
                }

                return;
            }

            if (IsBot && FlyTake is { } take)
            {
                ReplayFlyTake(take, time);
                return;
            }

            if (!IsBot || NoteIndex >= Notes.Count)
            {
                return;
            }

            var note = Notes[NoteIndex];

            if (time < note.Time)
            {
                return;
            }

            // Each note in the "chord" is hit separately on drums
            foreach (var chordNote in note.AllNotes)
            {
                Action = ConvertPadToAction(EngineParameters.Mode, chordNote.Pad);
                PadHit = chordNote.Pad;
                CheckForNoteHit();
            }
        }

        // Each strike goes through the same hit check as a player's pad press, so the fly's misses and overhits count.
        private void ReplayFlyTake(FlyTake take, double time)
        {
            while (_flyStrikeIndex < take.Strikes.Count && take.Strikes[_flyStrikeIndex].Time <= time)
            {
                StrikeAsFly(Array.IndexOf(FlyTake.PadNames, take.Strikes[_flyStrikeIndex].Pad));
                _flyStrikeIndex++;
            }
        }

        private void StrikeAsFly(int flyPad)
        {
            int pad = FlyTake.ToChartPad(EngineParameters.Mode, FlyTake.PadNames[flyPad]);

            // The fly has one leg for each color, so its strike lands on the pad of that color the chart asks for now: the cymbal or the tom, the orange or the green. With no such note in the window it lands on the tom, or on green.
            bool looking = true;
            for (int i = NoteIndex; looking && i < Notes.Count; i++)
            {
                foreach (var note in Notes[i].AllNotes)
                {
                    if (!IsNoteInWindow(note))
                    {
                        looking = false;
                        break;
                    }

                    if (!note.WasHit && !note.WasMissed && FlyTake.FromChartPad(EngineParameters.Mode, note.Pad) == flyPad)
                    {
                        pad = note.Pad;
                        looking = false;
                        break;
                    }
                }
            }

            Action = ConvertPadToAction(EngineParameters.Mode, pad);
            PadHit = pad;
            SubmitLaneNote(pad);
            CheckForNoteHit();
        }

        private void ResetPadState()
        {
            Action = null;
            PadHit = null;
            HitVelocity = null;
        }
    }
}