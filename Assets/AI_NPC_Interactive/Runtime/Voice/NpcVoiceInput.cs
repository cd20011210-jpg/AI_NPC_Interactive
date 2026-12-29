using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace AI_NPC_Interactive
{
    public sealed class NpcVoiceInput : MonoBehaviour
    {
        private AudioClip recording;
        private string microphoneDevice;
        private int sampleRate = 16000;

        public bool IsRecording { get { return recording != null && Microphone.IsRecording(microphoneDevice); } }

        public bool BeginRecording(int maximumSeconds, out string error)
        {
            error = null;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone))
            {
                UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Microphone);
                error = "已请求麦克风权限。允许后请再点一次语音输入。";
                return false;
            }
#endif
#if UNITY_IOS && !UNITY_EDITOR
            if (!Application.HasUserAuthorization(UserAuthorization.Microphone))
            {
                StartCoroutine(RequestMicrophonePermission());
                error = "请在系统提示中允许麦克风权限，然后再点一次语音输入。";
                return false;
            }
#endif
            string[] devices = Microphone.devices;
            if (devices == null || devices.Length == 0)
            {
                error = "没有检测到麦克风。请连接麦克风并检查系统权限。";
                return false;
            }

            microphoneDevice = devices[0];
            maximumSeconds = Mathf.Clamp(maximumSeconds, 3, 30);
            try
            {
                recording = Microphone.Start(microphoneDevice, false, maximumSeconds, sampleRate);
            }
            catch (Exception exception)
            {
                error = "无法启动麦克风：" + exception.Message;
                recording = null;
                return false;
            }

            if (recording == null)
            {
                error = "麦克风没有开始录音。请检查设备权限后重试。";
                return false;
            }
            return true;
        }

        public byte[] EndRecording(out string error)
        {
            error = null;
            if (recording == null)
            {
                error = "当前没有正在进行的录音。";
                return null;
            }

            AudioClip clip = recording;
            int framesRecorded = Microphone.GetPosition(microphoneDevice);
            Microphone.End(microphoneDevice);
            recording = null;

            if (framesRecorded <= 0)
            {
                Destroy(clip);
                error = "录音太短或没有收到麦克风数据。";
                return null;
            }

            int channels = Mathf.Max(1, clip.channels);
            int frames = Mathf.Min(framesRecorded, clip.samples);
            var samples = new float[frames * channels];
            if (!clip.GetData(samples, 0))
            {
                Destroy(clip);
                error = "无法读取麦克风录音。";
                return null;
            }

            byte[] wav = EncodeWav(samples, frames, channels, clip.frequency);
            Destroy(clip);
            return wav;
        }

        public void CancelRecording()
        {
            if (recording == null)
                return;
            if (Microphone.IsRecording(microphoneDevice))
                Microphone.End(microphoneDevice);
            Destroy(recording);
            recording = null;
        }

        private static byte[] EncodeWav(float[] samples, int frames, int channels, int frequency)
        {
            int dataLength = samples.Length * 2;
            using (var stream = new MemoryStream(44 + dataLength))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + dataLength);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
                writer.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)channels);
                writer.Write(frequency);
                writer.Write(frequency * channels * 2);
                writer.Write((short)(channels * 2));
                writer.Write((short)16);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                writer.Write(dataLength);

                for (int i = 0; i < samples.Length; i++)
                {
                    float sample = Mathf.Clamp(samples[i], -1f, 1f);
                    short pcm = (short)Mathf.RoundToInt(sample < 0f ? sample * 32768f : sample * 32767f);
                    writer.Write(pcm);
                }
                writer.Flush();
                return stream.ToArray();
            }
        }

#if UNITY_IOS && !UNITY_EDITOR
        private IEnumerator RequestMicrophonePermission()
        {
            yield return Application.RequestUserAuthorization(UserAuthorization.Microphone);
        }
#endif
    }
}
