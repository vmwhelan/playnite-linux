using Avalonia.Threading;
using Playnite.SDK;
using Playnite.SDK.Events;
using SDL2;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace Playnite.UI.Services
{
    /// <summary>
    /// Game controller input through SDL2, polled on the UI thread. Raises
    /// <see cref="ButtonPressed"/> for buttons and for the left stick mapped to
    /// directions, with auto-repeat for held directions (list navigation).
    /// </summary>
    public sealed class ControllerService : IDisposable
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private const short stickThreshold = 16000;
        private static readonly TimeSpan repeatDelay = TimeSpan.FromMilliseconds(400);
        private static readonly TimeSpan repeatInterval = TimeSpan.FromMilliseconds(110);

        private readonly Dictionary<int, IntPtr> controllers = new();
        private readonly Dictionary<ControllerInput, Stopwatch> held = new();
        private readonly Dictionary<ControllerInput, TimeSpan> nextRepeat = new();
        private readonly DispatcherTimer timer;
        private bool initialized;

        public event Action<ControllerInput> ButtonPressed;

        /// <summary>Every button going down or up, per controller (add-ons' controller events); no auto-repeat.</summary>
        public event Action<int, ControllerInput, ControllerInputState> ButtonStateChanged;

        /// <summary>A controller was connected (instance id, name).</summary>
        public event Action<int, string> ControllerConnected;

        public event Action<int, string> ControllerDisconnected;

        private readonly Dictionary<int, string> names = new();

        /// <summary>The connected controllers: instance id and name.</summary>
        public IReadOnlyList<(int Id, string Name)> Connected => names.Select(a => (a.Key, a.Value)).ToList();

        public int ConnectedCount => controllers.Count;

        public ControllerService()
        {
            try
            {
                // Our window is Avalonia's, not SDL's: without this SDL drops input
                // whenever none of its own windows has focus.
                SDL.SDL_SetHint(SDL.SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
                if (SDL.SDL_Init(SDL.SDL_INIT_GAMECONTROLLER) != 0)
                {
                    logger.Error($"SDL init failed: {SDL.SDL_GetError()}");
                    return;
                }

                var mappings = Path.Combine(AppContext.BaseDirectory, "gamecontrollerdb.txt");
                if (File.Exists(mappings))
                {
                    SDL.SDL_GameControllerAddMappingsFromFile(mappings);
                }

                initialized = true;
            }
            catch (DllNotFoundException e)
            {
                logger.Error(e, "SDL2 isn't installed; controller input is disabled.");
                return;
            }

            timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Input, (_, _) => Poll());
            timer.Start();
        }

        private void Poll()
        {
            while (SDL.SDL_PollEvent(out var e) == 1)
            {
                switch (e.type)
                {
                    case SDL.SDL_EventType.SDL_CONTROLLERDEVICEADDED:
                        Open(e.cdevice.which);
                        break;
                    case SDL.SDL_EventType.SDL_CONTROLLERDEVICEREMOVED:
                        Close(e.cdevice.which);
                        break;
                    case SDL.SDL_EventType.SDL_CONTROLLERBUTTONDOWN:
                        RaiseState(e.cbutton.which, MapButton((SDL.SDL_GameControllerButton)e.cbutton.button), ControllerInputState.Pressed);
                        Press(MapButton((SDL.SDL_GameControllerButton)e.cbutton.button));
                        break;
                    case SDL.SDL_EventType.SDL_CONTROLLERBUTTONUP:
                        RaiseState(e.cbutton.which, MapButton((SDL.SDL_GameControllerButton)e.cbutton.button), ControllerInputState.Released);
                        Release(MapButton((SDL.SDL_GameControllerButton)e.cbutton.button));
                        break;
                    case SDL.SDL_EventType.SDL_CONTROLLERAXISMOTION:
                        axisController = e.caxis.which;
                        HandleAxis((SDL.SDL_GameControllerAxis)e.caxis.axis, e.caxis.axisValue);
                        break;
                }
            }

            // Auto-repeat held directions.
            foreach (var pair in held)
            {
                var elapsed = pair.Value.Elapsed;
                if (elapsed >= nextRepeat[pair.Key])
                {
                    nextRepeat[pair.Key] = elapsed + repeatInterval;
                    ButtonPressed?.Invoke(pair.Key);
                }
            }
        }

        private void Open(int deviceIndex)
        {
            var controller = SDL.SDL_GameControllerOpen(deviceIndex);
            if (controller == IntPtr.Zero)
            {
                return;
            }

            var instanceId = SDL.SDL_JoystickInstanceID(SDL.SDL_GameControllerGetJoystick(controller));
            controllers[instanceId] = controller;
            var name = SDL.SDL_GameControllerName(controller);
            names[instanceId] = name;
            logger.Info($"Controller connected: {name}");
            ControllerConnected?.Invoke(instanceId, name);
        }

        private void Close(int instanceId)
        {
            if (controllers.Remove(instanceId, out var controller))
            {
                SDL.SDL_GameControllerClose(controller);
                names.Remove(instanceId, out var name);
                logger.Info("Controller disconnected.");
                ControllerDisconnected?.Invoke(instanceId, name);
            }
        }

        private static bool IsDirection(ControllerInput input)
        {
            return input is ControllerInput.DPadUp or ControllerInput.DPadDown or ControllerInput.DPadLeft or ControllerInput.DPadRight;
        }

        private void Press(ControllerInput input)
        {
            if (input == ControllerInput.None)
            {
                return;
            }

            ButtonPressed?.Invoke(input);
            if (IsDirection(input) && !held.ContainsKey(input))
            {
                held[input] = Stopwatch.StartNew();
                nextRepeat[input] = repeatDelay;
            }
        }

        private void Release(ControllerInput input)
        {
            held.Remove(input);
            nextRepeat.Remove(input);
        }

        private void HandleAxis(SDL.SDL_GameControllerAxis axis, short value)
        {
            // The left stick drives the same navigation as the d-pad.
            switch (axis)
            {
                case SDL.SDL_GameControllerAxis.SDL_CONTROLLER_AXIS_LEFTX:
                    SetStickDirection(ControllerInput.DPadLeft, value < -stickThreshold);
                    SetStickDirection(ControllerInput.DPadRight, value > stickThreshold);
                    break;
                case SDL.SDL_GameControllerAxis.SDL_CONTROLLER_AXIS_LEFTY:
                    SetStickDirection(ControllerInput.DPadUp, value < -stickThreshold);
                    SetStickDirection(ControllerInput.DPadDown, value > stickThreshold);
                    break;
                // Triggers are axes; treat a firm pull as one press.
                case SDL.SDL_GameControllerAxis.SDL_CONTROLLER_AXIS_TRIGGERLEFT:
                    SetTrigger(ControllerInput.TriggerLeft, value);
                    break;
                case SDL.SDL_GameControllerAxis.SDL_CONTROLLER_AXIS_TRIGGERRIGHT:
                    SetTrigger(ControllerInput.TriggerRight, value);
                    break;
            }
        }

        private readonly HashSet<ControllerInput> triggersDown = new();
        private int axisController;

        private void RaiseState(int instanceId, ControllerInput input, ControllerInputState state)
        {
            if (input != ControllerInput.None)
            {
                ButtonStateChanged?.Invoke(instanceId, input, state);
            }
        }

        private void SetTrigger(ControllerInput trigger, short value)
        {
            if (value > 20000 && triggersDown.Add(trigger))
            {
                RaiseState(axisController, trigger, ControllerInputState.Pressed);
                ButtonPressed?.Invoke(trigger);
            }
            else if (value < 8000 && triggersDown.Remove(trigger))
            {
                RaiseState(axisController, trigger, ControllerInputState.Released);
            }
        }

        private void SetStickDirection(ControllerInput direction, bool active)
        {
            if (active && !held.ContainsKey(direction))
            {
                Press(direction);
            }
            else if (!active && held.ContainsKey(direction))
            {
                Release(direction);
            }
        }

        private static ControllerInput MapButton(SDL.SDL_GameControllerButton button)
        {
            return button switch
            {
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_A => ControllerInput.A,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_B => ControllerInput.B,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_X => ControllerInput.X,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_Y => ControllerInput.Y,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_BACK => ControllerInput.Back,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_GUIDE => ControllerInput.Guide,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_START => ControllerInput.Start,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_LEFTSTICK => ControllerInput.LeftStick,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_RIGHTSTICK => ControllerInput.RightStick,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_LEFTSHOULDER => ControllerInput.LeftShoulder,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_RIGHTSHOULDER => ControllerInput.RightShoulder,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_DPAD_UP => ControllerInput.DPadUp,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_DPAD_DOWN => ControllerInput.DPadDown,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_DPAD_LEFT => ControllerInput.DPadLeft,
                SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_DPAD_RIGHT => ControllerInput.DPadRight,
                _ => ControllerInput.None
            };
        }

        public void Dispose()
        {
            timer?.Stop();
            foreach (var controller in controllers.Values)
            {
                SDL.SDL_GameControllerClose(controller);
            }

            controllers.Clear();
            if (initialized)
            {
                SDL.SDL_Quit();
            }
        }
    }
}
