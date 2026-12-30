using System;
using System.Collections.Generic;

namespace ClaudeGate
{
    internal sealed class PressRequest
    {
        public AgentWait Agent;
        public int Attempt;
        public bool Retry;
    }

    /// <summary>
    /// Tracks agents that are blocked/waiting. One Enter is requested when a prompt first appears;
    /// a small number of retries follow only while that same prompt remains pending.
    /// </summary>
    internal sealed class PromptTracker
    {
        private sealed class State
        {
            public AgentWait Agent;
            public int Attempts;
            public DateTime LastPressUtc;
        }

        private readonly Dictionary<string, State> states = new Dictionary<string, State>(StringComparer.Ordinal);

        public void Reset(List<AgentWait> cleared)
        {
            if (states.Count == 0) return;
            foreach (var state in states.Values) cleared.Add(state.Agent);
            states.Clear();
        }

        public void Tick(
            IList<AgentWait> waiting,
            int retryMs,
            int maxPresses,
            List<PressRequest> presses,
            List<AgentWait> cleared)
        {
            var current = new HashSet<string>(StringComparer.Ordinal);
            foreach (AgentWait agent in waiting) current.Add(agent.Key);

            var stale = new List<string>();
            foreach (string key in states.Keys)
            {
                if (!current.Contains(key)) stale.Add(key);
            }
            foreach (string key in stale)
            {
                cleared.Add(states[key].Agent);
                states.Remove(key);
            }

            DateTime now = DateTime.UtcNow;
            foreach (AgentWait agent in waiting)
            {
                State state;
                if (!states.TryGetValue(agent.Key, out state))
                {
                    state = new State();
                    state.Agent = agent;
                    state.Attempts = 0;
                    state.LastPressUtc = DateTime.MinValue;
                    states[agent.Key] = state;
                }
                else
                {
                    state.Agent = agent;
                }

                double sinceMs = (now - state.LastPressUtc).TotalMilliseconds;
                if (state.Attempts == 0)
                {
                    state.Attempts = 1;
                    state.LastPressUtc = now;
                    presses.Add(new PressRequest { Agent = agent, Attempt = 1, Retry = false });
                }
                else if (state.Attempts < maxPresses && sinceMs >= retryMs)
                {
                    state.Attempts++;
                    state.LastPressUtc = now;
                    presses.Add(new PressRequest { Agent = agent, Attempt = state.Attempts, Retry = true });
                }
            }
        }
    }
}

