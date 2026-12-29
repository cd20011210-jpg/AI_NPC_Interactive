using System.Collections;
using UnityEngine;

namespace AI_NPC_Interactive
{
    /// <summary>Procedural cosmetic animation for the generated demo avatar.</summary>
    public sealed class NpcAvatarController : MonoBehaviour
    {
        private Transform head;
        private Transform body;
        private Transform leftArm;
        private Transform rightArm;
        private Renderer bodyRenderer;
        private Renderer eyeRenderer;
        private Renderer mouthRenderer;
        private Quaternion leftArmHome;
        private Quaternion rightArmHome;
        private Quaternion headHome;
        private Coroutine gesture;
        private float idlePhase;

        public void Configure(Transform bodyPart, Transform headPart, Transform leftArmPivot,
            Transform rightArmPivot, Renderer bodyMesh, Renderer eyes, Renderer mouth)
        {
            body = bodyPart;
            head = headPart;
            leftArm = leftArmPivot;
            rightArm = rightArmPivot;
            bodyRenderer = bodyMesh;
            eyeRenderer = eyes;
            mouthRenderer = mouth;
            leftArmHome = leftArm != null ? leftArm.localRotation : Quaternion.identity;
            rightArmHome = rightArm != null ? rightArm.localRotation : Quaternion.identity;
            headHome = head != null ? head.localRotation : Quaternion.identity;
            SetMood("calm");
        }

        private void Update()
        {
            idlePhase += Time.deltaTime;
            if (body != null)
                body.localPosition = new Vector3(body.localPosition.x, 0.82f + Mathf.Sin(idlePhase * 1.8f) * 0.025f, body.localPosition.z);
        }

        public bool ExecuteToolAction(string action, string mood)
        {
            if (!SetMood(mood))
                return false;

            if (action != "idle" && action != "wave" && action != "nod" && action != "point_left" && action != "point_right")
                return false;

            if (gesture != null)
                StopCoroutine(gesture);
            gesture = StartCoroutine(PlayAction(action));
            return true;
        }

        private bool SetMood(string mood)
        {
            Color accent;
            switch (mood)
            {
                case "calm": accent = new Color(0.21f, 0.72f, 0.88f); break;
                case "happy": accent = new Color(0.42f, 0.91f, 0.66f); break;
                case "curious": accent = new Color(0.96f, 0.72f, 0.25f); break;
                case "concerned": accent = new Color(0.96f, 0.45f, 0.42f); break;
                default: return false;
            }

            if (bodyRenderer != null)
                bodyRenderer.material.color = Color.Lerp(new Color(0.13f, 0.20f, 0.32f), accent, 0.42f);
            if (eyeRenderer != null)
                eyeRenderer.material.color = accent;
            if (mouthRenderer != null)
                mouthRenderer.material.color = accent;
            return true;
        }

        private IEnumerator PlayAction(string action)
        {
            float duration = 0.75f;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float progress = Mathf.Clamp01(elapsed / duration);
                float pulse = Mathf.Sin(progress * Mathf.PI);

                if (action == "wave" && rightArm != null)
                {
                    float wag = Mathf.Sin(progress * Mathf.PI * 8f) * 28f;
                    rightArm.localRotation = rightArmHome * Quaternion.Euler(0f, 0f, -105f + wag);
                }
                else if (action == "point_left" && leftArm != null)
                {
                    leftArm.localRotation = leftArmHome * Quaternion.Euler(0f, 0f, 78f * pulse);
                }
                else if (action == "point_right" && rightArm != null)
                {
                    rightArm.localRotation = rightArmHome * Quaternion.Euler(0f, 0f, -78f * pulse);
                }
                else if (action == "nod" && head != null)
                {
                    head.localRotation = headHome * Quaternion.Euler(10f * pulse, 0f, 0f);
                }
                yield return null;
            }

            if (leftArm != null)
                leftArm.localRotation = leftArmHome;
            if (rightArm != null)
                rightArm.localRotation = rightArmHome;
            if (head != null)
                head.localRotation = headHome;
            gesture = null;
        }
    }
}
