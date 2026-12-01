using UnityEngine;
using UnityEngine.InputSystem;

namespace ChronoWild.Player
{
    /// <summary>
    /// Minimal first-person controller for validating terrain scale and travel routes.
    /// Survival rules can gate sprinting without replacing movement.
    /// Keys: WASD move, Shift run, Space jump, T resets the route timer,
    /// Esc releases the cursor.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class DebugFirstPersonController : MonoBehaviour
    {
        public float walkSpeed = 4f;
        public float runSpeed = 7f;
        public float jumpHeight = 1.1f;
        public float gravity = -20f;
        public float slideSpeed = 7f;
        public float lookSensitivity = 0.12f;
        [Tooltip("Esc frees the cursor and a click locks it again. Off when a game-state system (pause menu) owns the cursor.")]
        public bool handleCursor = true;
        public Transform cameraPivot;

        public float DistanceTravelled { get; private set; }
        public float TimerSeconds { get; private set; }
        public bool IsRunning { get; private set; }
        public bool SprintAvailable { get; set; } = true;
        /// <summary>Scales walking and running speed (survival: carrying logs, exhaustion).</summary>
        public float SpeedMultiplier { get; set; } = 1f;
        public bool JumpAvailable { get; set; } = true;

        [Header("Swimming")]
        [Tooltip("World height of the sea surface; below it the player swims. -Infinity disables water.")]
        public float waterLevel = float.NegativeInfinity;
        public float swimSpeed = 2.4f;
        [Tooltip("How far below the surface the feet float, so the eyes stay just above the water.")]
        public float floatDepth = 1.45f;
        /// <summary>The body is in the water: no gravity, no jumping, buoyancy keeps the head up.</summary>
        public bool Swimming { get; private set; }
        public bool HeadUnderwater => cameraPivot != null && cameraPivot.position.y < waterLevel;
        /// <summary>Set by the survival rules when the player is too exhausted to stay afloat.</summary>
        public bool Sinking { get; set; }
        /// <summary>Raised on touching ground after a fall, with the downward speed (m/s) and the drop height (m).</summary>
        public event System.Action<float, float> Landed;
        float fallSpeed, airStartY;
        bool wasGrounded = true;
        public float GroundSlope { get; private set; }
        /// <summary>Raw mouse movement this frame, shown by the info panel.</summary>
        public Vector2 LastMouseDelta { get; private set; }
        /// <summary>WASD input this frame (x strafe, y forward), for stamina rules.</summary>
        public Vector2 LastMoveInput { get; private set; }

        CharacterController controller;
        Camera playerView;
        float restFov;
        float pitch;
        float verticalVelocity;
        Vector3 lastPosition;
        bool hasSupport;
        Vector3 groundNormal = Vector3.up;

        void Awake()
        {
            controller = GetComponent<CharacterController>();
            controller.slopeLimit = Mathf.Min(controller.slopeLimit, 45f);
            playerView = GetComponentInChildren<Camera>();
            if (playerView) restFov = playerView.fieldOfView;
            if (cameraPivot == null && Camera.main != null)
                cameraPivot = Camera.main.transform;
        }

        void OnEnable()
        {
            lastPosition = transform.position;
            fallSpeed = 0f;
            verticalVelocity = 0f;
            airStartY = transform.position.y;
            wasGrounded = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard == null)
                return;

            if (handleCursor && keyboard.escapeKey.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            if (handleCursor && mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            if (mouse != null)
                LastMouseDelta = mouse.delta.ReadValue();

            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 look = mouse.delta.ReadValue() * lookSensitivity;
                transform.Rotate(0f, look.x, 0f);
                pitch = Mathf.Clamp(pitch - look.y, -85f, 85f);
                if (cameraPivot != null)
                    cameraPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }

            Vector2 input = Vector2.zero;
            if (keyboard.wKey.isPressed) input.y += 1f;
            if (keyboard.sKey.isPressed) input.y -= 1f;
            if (keyboard.dKey.isPressed) input.x += 1f;
            if (keyboard.aKey.isPressed) input.x -= 1f;
            input = Vector2.ClampMagnitude(input, 1f);
            LastMoveInput = input;

            IsRunning = SprintAvailable && keyboard.leftShiftKey.isPressed && input.y > 0f;
            float speed = (IsRunning ? runSpeed : walkSpeed) * SpeedMultiplier;
            Vector3 move = (transform.right * input.x + transform.forward * input.y) * speed;

            Swimming = transform.position.y + floatDepth - 0.15f < waterLevel;
            if (Swimming)
            {
                // Buoyancy holds the head at the surface; Space swims up, C dives, exhaustion sinks.
                move = (transform.right * input.x + transform.forward * input.y) * swimSpeed * SpeedMultiplier;
                IsRunning = false;
                float target = waterLevel - floatDepth;
                float wanted = Mathf.Clamp((target - transform.position.y) * 2.5f, -2f, 1.5f);
                if (keyboard.spaceKey.isPressed) wanted = 1.8f;
                if (keyboard.cKey.isPressed) wanted = -2f;
                if (Sinking) wanted = -1.1f;
                verticalVelocity = Mathf.MoveTowards(verticalVelocity, wanted, 6f * Time.deltaTime);
                fallSpeed = 0f;
                airStartY = transform.position.y;
            }
            else
            {
                if (controller.isGrounded)
                {
                    if (!wasGrounded && fallSpeed > 0f)
                        Landed?.Invoke(fallSpeed, airStartY - transform.position.y);
                    fallSpeed = 0f;
                    verticalVelocity = -2f;
                    if (JumpAvailable && GroundSlope <= controller.slopeLimit && keyboard.spaceKey.wasPressedThisFrame)
                        verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                }
                verticalVelocity += gravity * Time.deltaTime;
                // Highest point since leaving the ground: the drop is measured from there to the landing.
                airStartY = controller.isGrounded ? transform.position.y : Mathf.Max(airStartY, transform.position.y);
                if (!controller.isGrounded)
                    fallSpeed = Mathf.Max(fallSpeed, -verticalVelocity);
            }
            wasGrounded = controller.isGrounded && !Swimming;
            move.y = verticalVelocity;

            // Ground too steep to stand on slides the player down instead of pinning them in place.
            if (!Swimming && controller.isGrounded && GroundSlope > controller.slopeLimit + 1f)
                move += Vector3.ProjectOnPlane(Vector3.down, groundNormal).normalized * slideSpeed;

            hasSupport = false;
            groundNormal = Vector3.up;
            GroundSlope = 0f;
            controller.Move(move * Time.deltaTime);
            if (playerView)
            {
                float targetFov = restFov + (IsRunning && controller.velocity.sqrMagnitude > 4f ? 3f : 0f);
                playerView.fieldOfView = Mathf.Lerp(playerView.fieldOfView, targetFov, 1f - Mathf.Exp(-5f * Time.deltaTime));
            }

            if (keyboard.tKey.wasPressedThisFrame)
            {
                DistanceTravelled = 0f;
                TimerSeconds = 0f;
            }
            Vector3 delta = transform.position - lastPosition;
            delta.y = 0f;
            DistanceTravelled += delta.magnitude;
            TimerSeconds += Time.deltaTime;
            lastPosition = transform.position;
        }

        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            // Keep the supporting surface when a wall and the floor both report contacts.
            if (hit.normal.y <= .02f || (hasSupport && hit.normal.y <= groundNormal.y)) return;
            GroundSlope = Vector3.Angle(hit.normal, Vector3.up);
            hasSupport = true;
            groundNormal = hit.normal;
        }
    }
}
