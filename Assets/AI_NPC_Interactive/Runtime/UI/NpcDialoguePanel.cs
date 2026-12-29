using System;
using System.Collections.Generic;
using UnityEngine;

namespace AI_NPC_Interactive
{
    /// <summary>A dependency-free in-game chat panel built with Unity's IMGUI.</summary>
    public sealed class NpcDialoguePanel : MonoBehaviour
    {
        private sealed class Line
        {
            public string Speaker;
            public string Text;
            public bool IsUser;
        }

        public event Action<string> SendRequested;
        public event Action VoiceButtonRequested;
        public event Action CancelRequested;
        public event Action ClearRequested;

        private readonly List<Line> messages = new List<Line>();
        private readonly List<Texture2D> styleTextures = new List<Texture2D>();
        private Vector2 scroll;
        private string input = string.Empty;
        private string draft = string.Empty;
        private string status = "正在连接 NPC 服务…";
        private bool busy;
        private bool listening;
        private bool speechToTextAvailable;
        private bool textToSpeechAvailable;
        private bool capabilitiesLoaded;
        private bool scrollToEnd = true;
        private GUIStyle windowStyle;
        private GUIStyle headerStyle;
        private GUIStyle messageStyle;
        private GUIStyle userMessageStyle;
        private GUIStyle statusStyle;
        private GUIStyle inputStyle;
        private GUIStyle buttonStyle;

        public bool IsListening { get { return listening; } }

        public void AddUserMessage(string text)
        {
            messages.Add(new Line { Speaker = "你", Text = text, IsUser = true });
            LimitHistory();
            scrollToEnd = true;
        }

        public void AddAssistantMessage(string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                messages.Add(new Line { Speaker = "NPC", Text = text, IsUser = false });
            draft = string.Empty;
            LimitHistory();
            scrollToEnd = true;
        }

        public void AddSystemMessage(string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                messages.Add(new Line { Speaker = "状态", Text = text, IsUser = false });
            draft = string.Empty;
            LimitHistory();
            scrollToEnd = true;
        }

        public void SetDraft(string text)
        {
            draft = text ?? string.Empty;
            scrollToEnd = true;
        }

        public void SetStatus(string value)
        {
            status = value ?? string.Empty;
        }

        public void SetBusy(bool value)
        {
            busy = value;
        }

        public void SetListening(bool value)
        {
            listening = value;
        }

        public void SetCapabilities(NpcServiceCapabilities capabilities)
        {
            capabilitiesLoaded = true;
            speechToTextAvailable = capabilities != null && capabilities.speechToText;
            textToSpeechAvailable = capabilities != null && capabilities.textToSpeech;
            if (busy)
                return;
            if (capabilities == null || !capabilities.ready)
                status = "服务未就绪：检查本地代理和 DeepSeek 配置";
            else
                status = "已连接 · 语音识别 " + (speechToTextAvailable ? "可用" : "未配置") +
                         " · 语音播报 " + (textToSpeechAvailable ? "可用" : "未配置");
        }

        public void ClearMessages()
        {
            messages.Clear();
            draft = string.Empty;
            input = string.Empty;
            scrollToEnd = true;
        }

        private void EnsureStyles()
        {
            if (windowStyle != null)
                return;
            windowStyle = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(20, 20, 18, 16),
                normal = { background = MakeTexture(new Color(0.055f, 0.075f, 0.12f, 0.97f)) }
            };
            headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 22,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.90f, 0.95f, 1f) }
            };
            messageStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                wordWrap = true,
                richText = true,
                normal = { textColor = new Color(0.80f, 0.86f, 0.95f) }
            };
            userMessageStyle = new GUIStyle(messageStyle)
            {
                normal = { textColor = new Color(0.48f, 0.83f, 1f) }
            };
            statusStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                wordWrap = true,
                normal = { textColor = new Color(0.49f, 0.68f, 0.80f) }
            };
            inputStyle = new GUIStyle(GUI.skin.textField)
            {
                fontSize = 15,
                padding = new RectOffset(12, 10, 10, 8),
                normal = { textColor = Color.white, background = MakeTexture(new Color(0.10f, 0.13f, 0.19f)) }
            };
            buttonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(12, 12, 8, 8)
            };
        }

        private void OnGUI()
        {
            EnsureStyles();

            float width = Mathf.Clamp(Screen.width * 0.45f, 360f, 640f);
            width = Mathf.Min(width, Mathf.Max(320f, Screen.width - 24f));
            float height = Mathf.Clamp(Screen.height * 0.82f, 410f, 760f);
            height = Mathf.Min(height, Mathf.Max(360f, Screen.height - 24f));
            var rect = new Rect(18f, Mathf.Max(12f, Screen.height - height - 18f), width, height);
            GUI.Window(71934, rect, DrawWindow, GUIContent.none, windowStyle);
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();
            GUILayout.Label("NOVA  /  INTERACTIVE NPC", headerStyle, GUILayout.Height(30));
            GUILayout.Label(status, statusStyle, GUILayout.MinHeight(20));
            GUILayout.Space(8);

            float historyHeight = Mathf.Max(130f, Screen.height * 0.43f);
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(historyHeight));
            for (int i = 0; i < messages.Count; i++)
            {
                Line line = messages[i];
                GUIStyle style = line.IsUser ? userMessageStyle : messageStyle;
                GUILayout.Label("<b>" + EscapeRichText(line.Speaker) + "</b>\n" + EscapeRichText(line.Text), style,
                    GUILayout.ExpandWidth(true));
                GUILayout.Space(12);
            }
            if (!string.IsNullOrEmpty(draft))
            {
                GUILayout.Label("<b>NPC</b>\n" + EscapeRichText(draft) + " ▍", messageStyle,
                    GUILayout.ExpandWidth(true));
                GUILayout.Space(8);
            }
            if (busy && string.IsNullOrEmpty(draft))
                GUILayout.Label("<b>NPC</b>\n正在思考…", messageStyle);
            GUILayout.EndScrollView();

            if (scrollToEnd && Event.current.type == EventType.Repaint)
            {
                scroll.y = 100000f;
                scrollToEnd = false;
            }

            GUILayout.Space(10);
            GUILayout.BeginHorizontal();
            GUI.SetNextControlName("NpcChatInput");
            input = GUILayout.TextField(input, 2000, inputStyle, GUILayout.Height(42), GUILayout.ExpandWidth(true));
            bool canSend = !busy && !string.IsNullOrWhiteSpace(input);
            GUI.enabled = canSend;
            if (GUILayout.Button("发送", buttonStyle, GUILayout.Width(82), GUILayout.Height(42)))
                SubmitInput();
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            GUI.enabled = listening || (!busy && (!capabilitiesLoaded || speechToTextAvailable));
            string voiceLabel = listening ? "停止录音" : "语音输入";
            if (GUILayout.Button(voiceLabel, buttonStyle, GUILayout.Height(38)))
                VoiceButtonRequested?.Invoke();
            GUI.enabled = true;

            if (busy && GUILayout.Button("打断", buttonStyle, GUILayout.Height(38)))
                CancelRequested?.Invoke();
            if (GUILayout.Button("清空", buttonStyle, GUILayout.Height(38)))
                ClearRequested?.Invoke();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            Event current = Event.current;
            if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Return &&
                GUI.GetNameOfFocusedControl() == "NpcChatInput")
            {
                current.Use();
                if (current.shift)
                    input += "\n";
                else
                    SubmitInput();
            }
            GUILayout.EndVertical();
        }

        private void SubmitInput()
        {
            string message = input.Trim();
            if (message.Length == 0 || busy)
                return;
            input = string.Empty;
            SendRequested?.Invoke(message);
            GUI.FocusControl("NpcChatInput");
        }

        private void LimitHistory()
        {
            const int maximumVisibleLines = 80;
            if (messages.Count > maximumVisibleLines)
                messages.RemoveRange(0, messages.Count - maximumVisibleLines);
        }

        private static string EscapeRichText(string text)
        {
            if (text == null)
                return string.Empty;
            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        private Texture2D MakeTexture(Color color)
        {
            var texture = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixel(0, 0, color);
            texture.Apply();
            styleTextures.Add(texture);
            return texture;
        }

        private void OnDestroy()
        {
            for (int i = 0; i < styleTextures.Count; i++)
                if (styleTextures[i] != null)
                    Destroy(styleTextures[i]);
            styleTextures.Clear();
        }
    }
}
