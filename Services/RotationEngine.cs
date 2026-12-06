using System;
using System.Collections.Generic;
using Gw2RotationHelper.Models;
using Microsoft.Xna.Framework;

namespace Gw2RotationHelper.Services
{
    public class RotationEngine
    {
        private readonly KeybindService _keybinds;
        private readonly object _sync = new object();
        private List<RotationStep> _steps = new List<RotationStep>();
        private int _currentIndex = 0;
        private TimeSpan _outOfCombatTime = TimeSpan.Zero;
        private bool _wasInCombat = false;
        private readonly TimeSpan _resetDelay = TimeSpan.FromSeconds(5);

        public event EventHandler StateChanged;

        public int CurrentIndex { get { lock (_sync) return _currentIndex; } }
        public int StepCount { get { lock (_sync) return _steps.Count; } }

        public RotationEngine(KeybindService keybinds) { _keybinds = keybinds; }

        public void LoadSteps(IList<RotationStep> steps)
        {
            lock (_sync)
            {
                _steps = steps != null ? new List<RotationStep>(steps) : new List<RotationStep>();
                _currentIndex = 0;
                _outOfCombatTime = TimeSpan.Zero;
                _wasInCombat = false;
            }
            RaiseStateChanged();
        }

        public void Reset()
        {
            lock (_sync) { _currentIndex = 0; _outOfCombatTime = TimeSpan.Zero; }
            RaiseStateChanged();
        }

        public void Update(GameTime gameTime, bool isInCombat)
        {
            bool shouldReset = false;
            lock (_sync)
            {
                if (isInCombat)
                {
                    _outOfCombatTime = TimeSpan.Zero;
                    _wasInCombat = true;
                }
                else
                {
                    if (_wasInCombat || _outOfCombatTime > TimeSpan.Zero || _currentIndex != 0)
                    {
                        _outOfCombatTime += gameTime.ElapsedGameTime;
                        if (_outOfCombatTime >= _resetDelay && _steps.Count > 0 && _currentIndex != 0)
                        {
                            _currentIndex = 0;
                            _outOfCombatTime = TimeSpan.Zero;
                            _wasInCombat = false;
                            shouldReset = true;
                        }
                    }
                    if (!isInCombat && _outOfCombatTime >= _resetDelay) _wasInCombat = false;
                }
            }
            if (shouldReset) RaiseStateChanged();
        }

        public bool HandleKeyPress(Microsoft.Xna.Framework.Input.Keys key)
        {
            var slot = _keybinds.GetSlot(key);
            if (slot == LogicalSlot.None) return false;

            bool advanced = false;
            lock (_sync)
            {
                if (_steps.Count == 0) return false;
                if (StepMatches(_steps[_currentIndex], slot))
                {
                    Advance(1);
                    advanced = true;
                }
                else
                {
                    int nextIndex = (_currentIndex + 1) % _steps.Count;
                    if (_steps.Count > 1 && StepMatches(_steps[nextIndex], slot))
                    {
                        Advance(2);
                        advanced = true;
                    }
                }
            }

            if (advanced) RaiseStateChanged();
            return advanced;
        }

        private bool StepMatches(RotationStep step, LogicalSlot pressed)
        {
            if (step == null) return false;
            return _keybinds.StepMatchesSlot(step.Slot, pressed);
        }

        private void Advance(int count)
        {
            if (_steps.Count == 0) { _currentIndex = 0; return; }
            _currentIndex = (_currentIndex + count) % _steps.Count;
        }

        public IReadOnlyList<RotationStep> GetUpcomingSteps(int count)
        {
            lock (_sync)
            {
                var result = new List<RotationStep>();
                if (_steps.Count == 0) return result;
                for (int i = 0; i < count; i++)
                {
                    int idx = (_currentIndex + i) % _steps.Count;
                    result.Add(_steps[idx]);
                }
                return result;
            }
        }

        private void RaiseStateChanged()
        {
            try { StateChanged?.Invoke(this, EventArgs.Empty); } catch { }
        }
    }
}
