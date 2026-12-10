namespace DocCodeSamples.Tests
{
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Android;
    using UnityEngine.InputSystem.LowLevel;

    internal class QuerySensors
    {
        void CheckSensorPresent()
        {
            #region sensorPresent
            // Determine if a Gyroscope sensor device is present.
            if (UnityEngine.InputSystem.Gyroscope.current != null)
                Debug.Log("Gyroscope present");
            #endregion
        }

        void EnableSensor()
        {
            #region enableSensor
            InputSystem.EnableDevice(UnityEngine.InputSystem.Gyroscope.current);
            #endregion
        }

        void DisableSensor()
        {
            #region disableSensor
            InputSystem.DisableDevice(UnityEngine.InputSystem.Gyroscope.current);
            #endregion
        }

        void CheckSensorEnabled()
        {
            #region sensorEnabled
            if (UnityEngine.InputSystem.Gyroscope.current.enabled)
                Debug.Log("Gyroscope is enabled");
            #endregion
        }

        void SetSamplingFrequency()
        {
            #region samplingFrequency
            // Get sampling frequency of gyro.
            var frequency = UnityEngine.InputSystem.Gyroscope.current.samplingFrequency;

            // Set sampling frequency of gyro to sample 16 times per second.
            UnityEngine.InputSystem.Gyroscope.current.samplingFrequency = 16;
            #endregion
        }

        void ChooseAttitudeSensor()
        {
            #region androidAttitudeSensor
            AttitudeSensor attitudeSensor = InputSystem.GetDevice<AndroidRotationVector>();
            if (attitudeSensor == null)
            {
                attitudeSensor = InputSystem.GetDevice<AndroidGameRotationVector>();
                if (attitudeSensor == null)
                    Debug.LogError("AttitudeSensor is not available");
            }

            if (attitudeSensor != null)
                InputSystem.EnableDevice(attitudeSensor);
            #endregion
        }

        void EnableGamepadSensors(Gamepad gamepad)
        {
            #region gamepadSensors
            // Both properties are null if the gamepad has no such sensor.
            var gyroscope = gamepad.gyroscope;
            if (gyroscope != null)
                InputSystem.EnableDevice(gyroscope);

            var accelerometer = gamepad.accelerometer;
            if (accelerometer != null)
                InputSystem.EnableDevice(accelerometer);
            #endregion
        }
    }

    internal class QuerySensorsAccelerometerTrace
    {
        #region accelerometerTrace
        private InputEventTrace trace;

        void StartTrace()
        {
            InputSystem.EnableDevice(Accelerometer.current);

            trace = new InputEventTrace(Accelerometer.current);
            trace.Enable();
        }

        void Update()
        {
            foreach (var e in trace)
            {
                //...
            }
            trace.Clear();
        }
        #endregion
    }

    internal class QuerySensorsAccelerometerEvents
    {
        #region accelerometerEvents
        void OnEnable()
        {
            InputSystem.EnableDevice(Accelerometer.current);
            InputSystem.onEvent += OnInputEvent;
        }

        void OnDisable()
        {
            InputSystem.onEvent -= OnInputEvent;
            InputSystem.DisableDevice(Accelerometer.current);
        }

        void OnInputEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (device != Accelerometer.current)
                return;

            if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>())
                return;

            // The out overload confirms the event actually carries a value for this control:
            // a DeltaStateEvent might only cover part of the device's state.
            if (!Accelerometer.current.acceleration.ReadValueFromEvent(eventPtr, out var acceleration))
                return;

            // Process acceleration, or increment your own counter here.
        }
        #endregion
    }
}
