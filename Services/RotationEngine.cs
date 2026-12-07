using System;
using System.Collections.Generic;
using System.Linq;
using Gw2RotationHelper.Models;

namespace Gw2RotationHelper.Services
{
    /// <summary>
    /// The queue. Holds a flat list of steps and a pointer that moves when the player presses the slot
    /// the current step asks for. It knows nothing about keys, skills or the game.
    /// </summary>
    public class RotationEngine
    {
        private readonly object _sync = new object();
        private List<RotationStep> _steps = new List<RotationStep>();
        private bool _hasLoopSteps;
        private int _currentIndex;
        private bool _firstPass = true;
        private TimeSpan _outOfCombatTime = TimeSpan.Zero;

        public event EventHandler StateChanged;

        /// <summary>How long out of combat before the rotation returns to its first step.</summary>
        public TimeSpan ResetDelay { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>How many steps the player may skip by pressing the key of a later one.</summary>
        public int Lookahead { get; set; } = 1;

        public int CurrentIndex { get { lock (_sync) return _currentIndex; } }
        public int StepCount { get { lock (_sync) return _steps.Count; } }

        /// <summary>"position/total" counting only the steps played in the current pass.</summary>
        public string Progress
        {
            get
            {
                lock (_sync)
                {
                    Func<RotationStep, bool> played = s => _firstPass ? !s.LoopOnly : !_hasLoopSteps || !s.Once;
                    return $"{_steps.Take(_currentIndex).Count(played) + 1}/{_steps.Count(played)}";
                }
            }
        }

        public void LoadSteps(IList<RotationStep> steps)
        {
            lock (_sync)
            {
                _steps = steps != null ? new List<RotationStep>(steps) : new List<RotationStep>();
                _hasLoopSteps = _steps.Any(s => !s.Once);
                Rewind();
            }
            RaiseStateChanged();
        }

        public void Reset()
        {
            lock (_sync) Rewind();
            RaiseStateChanged();
        }

        /// <summary>Moves one step forward without a key press (manual resync).</summary>
        public void Skip()
        {
            lock (_sync)
            {
                if (_steps.Count == 0) return;
                MoveTo(Next(new Cursor(_currentIndex, _firstPass)));
            }
            RaiseStateChanged();
        }

        public void Update(TimeSpan elapsed, bool isInCombat)
        {
            bool reset = false;
            lock (_sync)
            {
                if (isInCombat || IsAtStart())
                {
                    _outOfCombatTime = TimeSpan.Zero;
                }
                else
                {
                    _outOfCombatTime += elapsed;
                    if (_outOfCombatTime >= ResetDelay)
                    {
                        Rewind();
                        reset = true;
                    }
                }
            }
            if (reset) RaiseStateChanged();
        }

        /// <summary>
        /// Called when the player presses the key of a skill slot. Advances when the slot belongs to the
        /// current step, or to one of the next <see cref="Lookahead"/> steps (the player skipped ahead).
        /// Steps without a known key never block: they are walked over for free.
        /// </summary>
        public bool HandleSlot(LogicalSlot pressed)
        {
            if (pressed == LogicalSlot.None) return false;

            bool advanced = false;
            lock (_sync)
            {
                if (_steps.Count == 0) return false;

                var cursor = new Cursor(_currentIndex, _firstPass);
                int skipped = 0;
                for (int guard = 0; guard < _steps.Count; guard++)
                {
                    var step = _steps[cursor.Index];
                    if (step.Slots.Contains(pressed))
                    {
                        MoveTo(Next(cursor));
                        advanced = true;
                        break;
                    }
                    if (step.HasSlot && ++skipped > Lookahead) break;
                    cursor = Next(cursor);
                }
            }

            if (advanced) RaiseStateChanged();
            return advanced;
        }

        /// <summary>The current step followed by the ones that come after it, in play order.</summary>
        public IReadOnlyList<RotationStep> GetUpcomingSteps(int count)
        {
            lock (_sync)
            {
                var result = new List<RotationStep>();
                if (_steps.Count == 0) return result;
                var cursor = new Cursor(_currentIndex, _firstPass);
                for (int i = 0; i < count; i++)
                {
                    result.Add(_steps[cursor.Index]);
                    cursor = Next(cursor);
                }
                return result;
            }
        }

        private struct Cursor
        {
            public readonly int Index;
            public readonly bool FirstPass;
            public Cursor(int index, bool firstPass) { Index = index; FirstPass = firstPass; }
        }

        /// <summary>Step after the cursor. Once the rotation has wrapped, opener steps are skipped.</summary>
        private Cursor Next(Cursor from)
        {
            int index = from.Index;
            bool firstPass = from.FirstPass;
            for (int guard = 0; guard <= _steps.Count; guard++)
            {
                index++;
                if (index >= _steps.Count) { index = 0; firstPass = false; }
                var step = _steps[index];
                if (firstPass ? !step.LoopOnly : !_hasLoopSteps || !step.Once) break;
            }
            return new Cursor(index, firstPass);
        }

        private void MoveTo(Cursor cursor)
        {
            _currentIndex = cursor.Index;
            _firstPass = cursor.FirstPass;
            _outOfCombatTime = TimeSpan.Zero;
        }

        private void Rewind()
        {
            _currentIndex = StartIndex();
            _firstPass = true;
            _outOfCombatTime = TimeSpan.Zero;
        }

        private int StartIndex() => Math.Max(0, _steps.FindIndex(s => !s.LoopOnly));

        private bool IsAtStart() => _firstPass && _currentIndex == StartIndex();

        private void RaiseStateChanged()
        {
            try { StateChanged?.Invoke(this, EventArgs.Empty); } catch { /* a faulty listener must not stop the queue */ }
        }
    }
}
