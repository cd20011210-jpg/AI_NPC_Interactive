using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace AI_NPC_Interactive
{
    public sealed class NpcConversationController : MonoBehaviour
    {
        private enum ConversationState
        {
            Idle,
            Listening,
            Transcribing,
            Thinking,
            Speaking,
            Cancelled,
            Failed
        }

        private const int MaximumToolRounds = 2;
        private NpcRuntimeConfig config;
        private NpcDialoguePanel panel;
        private NpcVoiceInput voiceInput;
        private NpcSpeechOutput speechOutput;
        private NpcAvatarController avatar;
        private NpcProxyClient client;
        private readonly List<NpcChatMessage> history = new List<NpcChatMessage>();
        private ConversationState state = ConversationState.Idle;
        private Coroutine conversationRoutine;
        private Coroutine transcriptionRoutine;
        private Coroutine speechRoutine;
        private float recordingStartedAt;
        private bool serviceReady;
        private bool speechToTextAvailable;
        private bool textToSpeechAvailable;
        private int pendingTurnHistoryCount = -1;
        private bool assistantTurnCompleted;

        public void Initialize(NpcRuntimeConfig runtimeConfig, NpcDialoguePanel dialoguePanel,
            NpcVoiceInput recorder, NpcSpeechOutput synthesizer, NpcAvatarController avatarController)
        {
            config = runtimeConfig;
            panel = dialoguePanel;
            voiceInput = recorder;
            speechOutput = synthesizer;
            avatar = avatarController;
            client = new NpcProxyClient(config);

            history.Clear();
            history.Add(new NpcChatMessage { role = "system", content = Limit(config.systemPrompt, 4000) });
            panel.SendRequested += OnSendRequested;
            panel.VoiceButtonRequested += OnVoiceButtonRequested;
            panel.CancelRequested += CancelCurrentOperation;
            panel.ClearRequested += ClearConversation;
            StartCoroutine(CheckService());
        }

        private IEnumerator CheckService()
        {
            while (!serviceReady)
            {
                yield return client.CheckHealth(capabilities =>
                {
                    serviceReady = capabilities != null && capabilities.ready;
                    speechToTextAvailable = capabilities != null && capabilities.speechToText;
                    textToSpeechAvailable = capabilities != null && capabilities.textToSpeech;
                    panel.SetCapabilities(capabilities);
                });
                if (!serviceReady)
                    yield return new WaitForSecondsRealtime(5f);
            }
        }

        private void Update()
        {
            if (state == ConversationState.Listening && Time.unscaledTime - recordingStartedAt >= config.maxRecordingSeconds)
                StopAndTranscribe();
        }

        private void OnSendRequested(string text)
        {
            if (state != ConversationState.Idle || !serviceReady)
            {
                if (!serviceReady)
                    panel.SetStatus("NPC 服务未连接。先启动 Backend，再检查 DeepSeek 配置。");
                return;
            }

            string safeText = Limit(text == null ? string.Empty : text.Trim(), 2000);
            if (string.IsNullOrWhiteSpace(safeText))
                return;

            TrimHistoryForNextTurn();
            pendingTurnHistoryCount = history.Count;
            assistantTurnCompleted = false;
            history.Add(new NpcChatMessage { role = "user", content = safeText });
            panel.AddUserMessage(safeText);
            state = ConversationState.Thinking;
            panel.SetBusy(true);
            panel.SetStatus("NPC 正在思考…");
            conversationRoutine = StartCoroutine(RunAssistantTurn());
        }

        private void OnVoiceButtonRequested()
        {
            if (state == ConversationState.Listening)
            {
                StopAndTranscribe();
                return;
            }
            if (state != ConversationState.Idle)
                return;
            if (!speechToTextAvailable)
            {
                panel.SetStatus("语音识别服务未配置。请设置后端 STT_BASE_URL 和 STT_API_KEY。");
                return;
            }

            speechOutput.Stop();
            string error;
            if (!voiceInput.BeginRecording(config.maxRecordingSeconds, out error))
            {
                panel.SetStatus(error);
                panel.AddSystemMessage(error);
                return;
            }

            state = ConversationState.Listening;
            recordingStartedAt = Time.unscaledTime;
            panel.SetListening(true);
            panel.SetBusy(true);
            panel.SetStatus("正在听… 再点一次可结束录音。");
        }

        private void StopAndTranscribe()
        {
            if (state != ConversationState.Listening)
                return;

            byte[] wav = voiceInput.EndRecording(out string error);
            panel.SetListening(false);
            if (wav == null)
            {
                state = ConversationState.Idle;
                panel.SetBusy(false);
                panel.SetStatus(error);
                panel.AddSystemMessage(error);
                return;
            }

            state = ConversationState.Transcribing;
            panel.SetStatus("正在识别语音…");
            transcriptionRoutine = StartCoroutine(TranscribeAndSend(wav));
        }

        private IEnumerator TranscribeAndSend(byte[] wav)
        {
            string transcript = null;
            string error = null;
            yield return client.Transcribe(wav, text => transcript = text, message => error = message);
            transcriptionRoutine = null;
            if (state != ConversationState.Transcribing)
                yield break;

            state = ConversationState.Idle;
            panel.SetBusy(false);
            panel.SetStatus("已完成語音識別");
            if (!string.IsNullOrWhiteSpace(transcript))
                OnSendRequested(transcript);
            else if (!string.IsNullOrEmpty(error))
            {
                panel.SetStatus(error);
                panel.AddSystemMessage(error);
            }
        }

        private IEnumerator RunAssistantTurn()
        {
            var completeTurnText = new StringBuilder();
            int toolRounds = 0;

            while (toolRounds <= MaximumToolRounds)
            {
                var passText = new StringBuilder();
                var assembler = new NpcToolCallAssembler();
                string requestError = null;
                NpcChatRequest body = client.CreateChatRequest(history);
                yield return client.StreamChat(body,
                    fragment =>
                    {
                        passText.Append(fragment);
                        completeTurnText.Append(fragment);
                        panel.SetDraft(completeTurnText.ToString());
                    },
                    assembler.Add,
                    error => requestError = error);

                if (state != ConversationState.Thinking)
                    yield break;
                if (!string.IsNullOrEmpty(requestError))
                {
                    state = ConversationState.Failed;
                    RollbackPendingTurn();
                    panel.SetDraft(string.Empty);
                    panel.SetStatus(requestError);
                    panel.AddSystemMessage(requestError);
                    serviceReady = false;
                    StartCoroutine(CheckService());
                    FinishBusyState();
                    yield break;
                }

                NpcToolCall[] calls = assembler.Build();
                for (int i = 0; i < calls.Length; i++)
                    if (string.IsNullOrWhiteSpace(calls[i].id))
                        calls[i].id = "npc_call_" + i + "_" + Guid.NewGuid().ToString("N");
                if (calls.Length == 0)
                {
                    string answer = completeTurnText.ToString().Trim();
                    if (string.IsNullOrEmpty(answer))
                        answer = "我暂时没有生成可显示的回答，请再问一次。";
                    history.Add(new NpcChatMessage { role = "assistant", content = Limit(answer, 12000) });
                    MarkTurnCompleted();
                    panel.AddAssistantMessage(answer);
                    string statusAfterTurn = null;
                    if (textToSpeechAvailable && speechOutput != null)
                    {
                        state = ConversationState.Speaking;
                        panel.SetStatus("正在播报…");
                        string speechError = null;
                        speechRoutine = StartCoroutine(speechOutput.Speak(client, answer, message => speechError = message));
                        yield return speechRoutine;
                        speechRoutine = null;
                        if (!string.IsNullOrEmpty(speechError))
                            statusAfterTurn = "文字回复已完成；" + speechError;
                    }
                    FinishBusyState(statusAfterTurn);
                    yield break;
                }

                history.Add(new NpcChatMessage
                {
                    role = "assistant",
                    content = passText.ToString(),
                    tool_calls = calls
                });

                if (toolRounds >= MaximumToolRounds)
                {
                    const string limitMessage = "本轮动作调用已达到上限。你可以继续提问。";
                    for (int i = 0; i < calls.Length; i++)
                    {
                        history.Add(new NpcChatMessage
                        {
                            role = "tool",
                            tool_call_id = calls[i].id,
                            content = "{\"ok\":false,\"error\":\"The action-call limit was reached.\"}"
                        });
                    }
                    string limitedAnswer = completeTurnText.ToString().Trim();
                    if (string.IsNullOrEmpty(limitedAnswer))
                        limitedAnswer = limitMessage;
                    else
                        limitedAnswer += "\n\n" + limitMessage;
                    panel.AddAssistantMessage(limitedAnswer);
                    history.Add(new NpcChatMessage { role = "assistant", content = Limit(limitedAnswer, 12000) });
                    MarkTurnCompleted();
                    FinishBusyState();
                    yield break;
                }

                panel.SetStatus("NPC 正在执行安全的角色动作…");
                int executedCalls = 0;
                for (int i = 0; i < calls.Length; i++)
                {
                    NpcToolCall call = calls[i];
                    string result;
                    if (executedCalls >= 2)
                    {
                        result = "{\"ok\":false,\"error\":\"At most two cosmetic actions are allowed per reply.\"}";
                    }
                    else
                    {
                        result = ExecuteTool(call, out bool executed);
                        if (executed)
                            executedCalls++;
                    }
                    history.Add(new NpcChatMessage
                    {
                        role = "tool",
                        tool_call_id = call.id,
                        content = result
                    });
                }

                toolRounds++;
            }
            FinishBusyState();
        }

        private string ExecuteTool(NpcToolCall call, out bool executed)
        {
            executed = false;
            if (call == null || string.IsNullOrWhiteSpace(call.id) || call.function == null || call.function.name != "npc_action")
                return "{\"ok\":false,\"error\":\"Unsupported action tool.\"}";

            try
            {
                NpcActionArguments arguments = JsonUtility.FromJson<NpcActionArguments>(call.function.arguments);
                if (arguments == null || avatar == null || !avatar.ExecuteToolAction(arguments.action, arguments.mood))
                    return "{\"ok\":false,\"error\":\"Action or mood is outside the allowlist.\"}";
                executed = true;
                return "{\"ok\":true,\"action\":\"" + arguments.action + "\",\"mood\":\"" + arguments.mood + "\"}";
            }
            catch (Exception)
            {
                return "{\"ok\":false,\"error\":\"Invalid action arguments.\"}";
            }
        }

        private void ClearConversation()
        {
            CancelCurrentOperation();
            history.Clear();
            history.Add(new NpcChatMessage { role = "system", content = Limit(config.systemPrompt, 4000) });
            panel.ClearMessages();
            panel.SetStatus(serviceReady ? "对话已清空" : "服务未连接");
        }

        private void CancelCurrentOperation()
        {
            if (client != null)
                client.CancelAllRequests();
            if (conversationRoutine != null)
            {
                StopCoroutine(conversationRoutine);
                conversationRoutine = null;
            }
            if (transcriptionRoutine != null)
            {
                StopCoroutine(transcriptionRoutine);
                transcriptionRoutine = null;
            }
            if (speechRoutine != null)
            {
                StopCoroutine(speechRoutine);
                speechRoutine = null;
            }
            if (voiceInput != null)
                voiceInput.CancelRecording();
            if (speechOutput != null)
                speechOutput.Stop();
            if (panel != null)
            {
                panel.SetListening(false);
                panel.SetDraft(string.Empty);
            }

            if (state != ConversationState.Idle)
            {
                state = ConversationState.Cancelled;
                if (!assistantTurnCompleted)
                    RollbackPendingTurn();
                if (panel != null)
                    panel.AddSystemMessage("本次操作已打断。");
            }
            FinishBusyState();
        }

        private void FinishBusyState(string finalStatus = null)
        {
            state = ConversationState.Idle;
            if (panel != null)
            {
                panel.SetBusy(false);
                panel.SetListening(false);
                if (!string.IsNullOrEmpty(finalStatus))
                    panel.SetStatus(finalStatus);
                else if (serviceReady)
                    panel.SetStatus("已就绪");
            }
            conversationRoutine = null;
            transcriptionRoutine = null;
            speechRoutine = null;
            pendingTurnHistoryCount = -1;
            assistantTurnCompleted = false;
        }

        private void MarkTurnCompleted()
        {
            assistantTurnCompleted = true;
            pendingTurnHistoryCount = -1;
        }

        private void RollbackPendingTurn()
        {
            if (pendingTurnHistoryCount >= 1 && pendingTurnHistoryCount < history.Count)
                history.RemoveRange(pendingTurnHistoryCount, history.Count - pendingTurnHistoryCount);
            pendingTurnHistoryCount = -1;
        }

        private void TrimHistoryForNextTurn()
        {
            int maximum = Mathf.Clamp(config.maxHistoryMessages, 8, 60);
            while (history.Count >= maximum)
            {
                int firstUser = history.FindIndex(1, message => message.role == "user");
                if (firstUser < 0)
                    break;
                int nextUser = history.FindIndex(firstUser + 1, message => message.role == "user");
                int end = nextUser < 0 ? history.Count : nextUser;
                history.RemoveRange(firstUser, end - firstUser);
            }
        }

        private static string Limit(string text, int maximum)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maximum)
                return text ?? string.Empty;
            return text.Substring(0, maximum);
        }

        private void OnDestroy()
        {
            CancelCurrentOperation();
            if (panel != null)
            {
                panel.SendRequested -= OnSendRequested;
                panel.VoiceButtonRequested -= OnVoiceButtonRequested;
                panel.CancelRequested -= CancelCurrentOperation;
                panel.ClearRequested -= ClearConversation;
            }
        }
    }
}
