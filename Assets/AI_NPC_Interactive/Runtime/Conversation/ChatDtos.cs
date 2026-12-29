using System;

namespace AI_NPC_Interactive
{
    [Serializable]
    public sealed class NpcChatMessage
    {
        public string role;
        public string content;
        public string name;
        public string tool_call_id;
        public NpcToolCall[] tool_calls;
    }

    [Serializable]
    public sealed class NpcToolCall
    {
        public string id;
        public string type = "function";
        public NpcToolFunction function;
    }

    [Serializable]
    public sealed class NpcToolFunction
    {
        public string name;
        public string arguments;
    }

    [Serializable]
    public sealed class NpcChatRequest
    {
        public string model;
        public NpcChatMessage[] messages;
        public bool stream = true;
        public int max_tokens = 1024;
        public NpcThinking thinking = new NpcThinking();
        public NpcChatTool[] tools;
        public string tool_choice = "auto";
    }

    [Serializable]
    public sealed class NpcThinking
    {
        public string type = "disabled";
    }

    [Serializable]
    public sealed class NpcChatTool
    {
        public string type = "function";
        public NpcChatToolFunction function;
    }

    [Serializable]
    public sealed class NpcChatToolFunction
    {
        public string name;
        public string description;
        public NpcActionParameters parameters;
    }

    [Serializable]
    public sealed class NpcActionParameters
    {
        public string type = "object";
        public NpcActionProperties properties;
        public string[] required = { "action", "mood" };
        public bool additionalProperties;
    }

    [Serializable]
    public sealed class NpcActionProperties
    {
        public NpcStringEnumProperty action;
        public NpcStringEnumProperty mood;
    }

    [Serializable]
    public sealed class NpcStringEnumProperty
    {
        public string type = "string";
        public string description;
        public string[] @enum;
    }

    [Serializable]
    public sealed class NpcActionArguments
    {
        public string action;
        public string mood;
    }

    [Serializable]
    public sealed class NpcStreamEnvelope
    {
        public NpcStreamChoice[] choices;
        public NpcApiError error;
    }

    [Serializable]
    public sealed class NpcStreamChoice
    {
        public NpcStreamDelta delta;
        public string finish_reason;
    }

    [Serializable]
    public sealed class NpcStreamDelta
    {
        public string content;
        public NpcToolCallDelta[] tool_calls;
    }

    [Serializable]
    public sealed class NpcToolCallDelta
    {
        public int index;
        public string id;
        public string type;
        public NpcToolFunctionDelta function;
    }

    [Serializable]
    public sealed class NpcToolFunctionDelta
    {
        public string name;
        public string arguments;
    }

    [Serializable]
    public sealed class NpcApiError
    {
        public string message;
        public string type;
        public string code;
    }

    [Serializable]
    public sealed class NpcTranscriptionResponse
    {
        public string text;
    }

    [Serializable]
    public sealed class NpcServiceCapabilities
    {
        public bool ready;
        public bool speechToText;
        public bool textToSpeech;
    }
}
