using System;
using System.Collections;
using UnityEngine;

namespace AI_NPC_Interactive
{
    public sealed class NpcSpeechOutput : MonoBehaviour
    {
        private AudioSource audioSource;
        private AudioClip currentClip;

        public void Initialize(AudioSource source)
        {
            audioSource = source;
        }

        public IEnumerator Speak(NpcProxyClient client, string text, Action<string> onError)
        {
            if (audioSource == null || string.IsNullOrWhiteSpace(text))
                yield break;

            AudioClip receivedClip = null;
            string requestError = null;
            yield return client.SynthesizeSpeech(text, clip => receivedClip = clip, error => requestError = error);
            if (receivedClip == null)
            {
                if (!string.IsNullOrEmpty(requestError))
                    onError?.Invoke(requestError);
                yield break;
            }

            currentClip = receivedClip;
            audioSource.Stop();
            audioSource.clip = currentClip;
            audioSource.Play();
            while (audioSource != null && audioSource.isPlaying)
                yield return null;

            audioSource.clip = null;
            Destroy(currentClip);
            currentClip = null;
        }

        public void Stop()
        {
            if (audioSource != null)
            {
                audioSource.Stop();
                audioSource.clip = null;
            }
            if (currentClip != null)
            {
                Destroy(currentClip);
                currentClip = null;
            }
        }

        private void OnDestroy()
        {
            Stop();
        }
    }
}
