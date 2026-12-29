using UnityEngine;

namespace AI_NPC_Interactive
{
    public sealed class NpcDemoBootstrap : MonoBehaviour
    {
        [SerializeField] private NpcRuntimeConfig config;
        private NpcRuntimeConfig runtimeFallback;
        private bool initialized;

        private void Start()
        {
            if (initialized)
                return;
            initialized = true;

            EnsureCameraAndLighting();
            CreateGround();
            NpcAvatarController avatar = CreateAvatar();

            var dialogueObject = new GameObject("NPC Dialogue Panel");
            dialogueObject.transform.SetParent(transform, false);
            NpcDialoguePanel panel = dialogueObject.AddComponent<NpcDialoguePanel>();

            NpcVoiceInput voiceInput = gameObject.AddComponent<NpcVoiceInput>();
            NpcSpeechOutput speechOutput = gameObject.AddComponent<NpcSpeechOutput>();
            NpcConversationController conversation = gameObject.AddComponent<NpcConversationController>();

            AudioSource audioSource = avatar.gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
            audioSource.volume = 1f;
            speechOutput.Initialize(audioSource);

            if (config == null)
            {
                runtimeFallback = ScriptableObject.CreateInstance<NpcRuntimeConfig>();
                config = runtimeFallback;
            }
            conversation.Initialize(config, panel, voiceInput, speechOutput, avatar);
            panel.AddSystemMessage("你好，我是 Nova。你可以打字聊天；配置语音服务后，也可以直接对我说话。NPC 动作只影响这个演示角色。\n\n提示：先启动 Backend 服务，再在下方输入消息。");
        }

        private void EnsureCameraAndLighting()
        {
            Camera camera = Camera.main;
            if (camera == null)
            {
                var cameraObject = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                cameraObject.tag = "MainCamera";
                camera = cameraObject.GetComponent<Camera>();
            }

            camera.transform.position = new Vector3(0f, 1.8f, -6.8f);
            camera.transform.LookAt(new Vector3(0f, 1.2f, 0f));
            camera.fieldOfView = 39f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.035f, 0.055f, 0.09f);

            if (FindObjectOfType<Light>() == null)
            {
                var lightObject = new GameObject("Soft Key Light", typeof(Light));
                Light light = lightObject.GetComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.15f;
                light.color = new Color(0.78f, 0.88f, 1f);
                lightObject.transform.rotation = Quaternion.Euler(37f, -32f, 0f);
            }

            RenderSettings.ambientLight = new Color(0.28f, 0.34f, 0.43f);
        }

        private static void CreateGround()
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Demo Floor";
            ground.transform.position = new Vector3(0f, -0.04f, 0f);
            ground.transform.localScale = new Vector3(7f, 1f, 7f);
            Renderer renderer = ground.GetComponent<Renderer>();
            renderer.material = CreateMaterial(new Color(0.075f, 0.105f, 0.16f));
        }

        private static NpcAvatarController CreateAvatar()
        {
            var avatarObject = new GameObject("Nova NPC");
            avatarObject.transform.position = new Vector3(1.25f, 0f, 0.25f);

            Transform bodyAnchor = CreateAnchor("Body", avatarObject.transform, new Vector3(0f, 0.82f, 0f));
            GameObject bodyObject = CreatePart(PrimitiveType.Capsule, "Body Shell", bodyAnchor,
                Vector3.zero, new Vector3(0.72f, 0.82f, 0.55f), new Color(0.12f, 0.24f, 0.37f));

            Transform head = CreateAnchor("Head", avatarObject.transform, new Vector3(0f, 1.82f, 0f));
            GameObject headObject = CreatePart(PrimitiveType.Sphere, "Head Shell", head,
                Vector3.zero, new Vector3(0.59f, 0.57f, 0.52f), new Color(0.17f, 0.28f, 0.42f));
            GameObject eyes = CreatePart(PrimitiveType.Sphere, "Eyes", head,
                new Vector3(0f, 0.025f, -0.231f), new Vector3(0.30f, 0.065f, 0.04f), new Color(0.24f, 0.82f, 1f));
            CreatePart(PrimitiveType.Sphere, "Left Eye", head,
                new Vector3(-0.09f, 0.026f, -0.27f), new Vector3(0.045f, 0.045f, 0.025f), new Color(0.92f, 0.98f, 1f));
            CreatePart(PrimitiveType.Sphere, "Right Eye", head,
                new Vector3(0.09f, 0.026f, -0.27f), new Vector3(0.045f, 0.045f, 0.025f), new Color(0.92f, 0.98f, 1f));
            GameObject mouth = CreatePart(PrimitiveType.Sphere, "Mouth", head,
                new Vector3(0f, -0.11f, -0.265f), new Vector3(0.13f, 0.025f, 0.025f), new Color(0.24f, 0.82f, 1f));

            Transform leftArm = CreateArm("Left Arm", avatarObject.transform, -1f);
            Transform rightArm = CreateArm("Right Arm", avatarObject.transform, 1f);

            CreatePart(PrimitiveType.Sphere, "Chest Light", avatarObject.transform,
                new Vector3(0f, 0.91f, -0.43f), new Vector3(0.10f, 0.10f, 0.035f), new Color(0.24f, 0.82f, 1f));

            NpcAvatarController controller = avatarObject.AddComponent<NpcAvatarController>();
            controller.Configure(bodyAnchor, head, leftArm, rightArm,
                bodyObject.GetComponent<Renderer>(), eyes.GetComponent<Renderer>(), mouth.GetComponent<Renderer>());
            return controller;
        }

        private static Transform CreateArm(string name, Transform parent, float side)
        {
            Transform pivot = CreateAnchor(name, parent, new Vector3(side * 0.47f, 1.21f, 0f));
            CreatePart(PrimitiveType.Capsule, name + " Mesh", pivot,
                new Vector3(side * 0.13f, -0.22f, 0f), new Vector3(0.17f, 0.35f, 0.17f), new Color(0.18f, 0.34f, 0.49f));
            return pivot;
        }

        private static Transform CreateAnchor(string name, Transform parent, Vector3 localPosition)
        {
            var anchor = new GameObject(name);
            anchor.transform.SetParent(parent, false);
            anchor.transform.localPosition = localPosition;
            return anchor.transform;
        }

        private static GameObject CreatePart(PrimitiveType shape, string name, Transform parent,
            Vector3 localPosition, Vector3 localScale, Color color)
        {
            GameObject part = GameObject.CreatePrimitive(shape);
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPosition;
            part.transform.localScale = localScale;
            Collider collider = part.GetComponent<Collider>();
            if (collider != null)
                Destroy(collider);
            part.GetComponent<Renderer>().material = CreateMaterial(color);
            return part;
        }

        private static Material CreateMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");
            var material = new Material(shader) { color = color };
            return material;
        }

        private void OnDestroy()
        {
            if (runtimeFallback != null)
                Destroy(runtimeFallback);
        }
    }
}
