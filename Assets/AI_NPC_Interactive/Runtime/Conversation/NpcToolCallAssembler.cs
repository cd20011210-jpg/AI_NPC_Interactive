using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AI_NPC_Interactive
{
    internal sealed class NpcToolCallAssembler
    {
        private sealed class PartialCall
        {
            public string Id;
            public string Name;
            public readonly StringBuilder Arguments = new StringBuilder();
        }

        private readonly Dictionary<int, PartialCall> calls = new Dictionary<int, PartialCall>();

        public void Add(NpcToolCallDelta[] deltas)
        {
            if (deltas == null)
                return;

            foreach (NpcToolCallDelta delta in deltas)
            {
                if (delta == null || delta.index < 0 || delta.index > 3)
                    continue;

                if (!calls.TryGetValue(delta.index, out PartialCall call))
                {
                    call = new PartialCall();
                    calls.Add(delta.index, call);
                }

                if (!string.IsNullOrEmpty(delta.id))
                    call.Id = delta.id;
                if (delta.function != null)
                {
                    if (!string.IsNullOrEmpty(delta.function.name))
                        call.Name = delta.function.name;
                    if (!string.IsNullOrEmpty(delta.function.arguments))
                        call.Arguments.Append(delta.function.arguments);
                }
            }
        }

        public NpcToolCall[] Build()
        {
            return calls.OrderBy(pair => pair.Key)
                .Select(pair => new NpcToolCall
                {
                    id = pair.Value.Id,
                    type = "function",
                    function = new NpcToolFunction
                    {
                        name = pair.Value.Name,
                        arguments = pair.Value.Arguments.ToString()
                    }
                })
                .ToArray();
        }
    }
}
