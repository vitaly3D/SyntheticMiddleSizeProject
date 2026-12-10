using System;

namespace UnityEngine.InputSystem
{
    // Which device is .current of its type: the rules that run when a device is added, changed or removed.
    internal partial class InputManager
    {
        // Used on add and on usage change: the device becomes current, or only its own user class's .current.
        private void MakeCurrentIfAutomatic(InputDevice device)
        {
            if (ShouldMakeCurrentAutomatically(device))
                device.MakeCurrent();
            else if (IsUserClassBelowTypeOwningCurrent(device))
                MakeCurrentKeepingTypeOwningCurrent(device);
        }

        // A class declared outside the Input System below the class that owns .current, such as MyGyro : Gyroscope.
        // It can declare its own .current, which only its MakeCurrent() override can set. A class generated for a
        // precompiled layout isn't one: refer to GetClassOfLayout().
        private bool IsUserClassBelowTypeOwningCurrent(InputDevice device)
        {
            // Runs on every removal: rule out Input System classes before the layout lookup.
            if (device.GetType().Assembly == typeof(InputDevice).Assembly)
                return false;
            var type = GetClassOfLayout(device);
            return type != GetTypeOwningCurrent(device) && type.Assembly != typeof(InputDevice).Assembly;
        }

        // Returns the device's class. For a class generated for a precompiled layout, such as FastMouse, returns its
        // base class instead, which is the class registered for the layout. A generated class declares no .current of
        // its own.
        private Type GetClassOfLayout(InputDevice device)
        {
            var type = device.GetType();
            var layout = device.m_Layout;
            if (m_Layouts.precompiledLayouts.ContainsKey(layout) && m_Layouts.TryFindLayoutForType(type) != layout)
                return type.BaseType;
            return type;
        }

        // Sets the device's own .current without moving the .current of the class that owns .current: makes the device
        // current, then makes the previous current device of that class current again. The search includes the
        // device: if it already is .current, it keeps it. If the previous device shares a user class with the device
        // below that class, giving it back would also undo the device's own .current: the device then takes .current
        // at every level.
        private void MakeCurrentKeepingTypeOwningCurrent(InputDevice device)
        {
            var currentType = GetTypeOwningCurrent(device);
            InputDevice previous = null;
            for (var i = 0; i < m_DevicesCount; ++i)
            {
                var other = m_Devices[i];
                // A device never made current isn't a previous one, because there's nothing to give back.
                if (currentType.IsInstanceOfType(other) && other.m_MadeCurrentOrder > 0 &&
                    (previous == null || other.m_MadeCurrentOrder > previous.m_MadeCurrentOrder))
                    previous = other;
            }

            device.MakeCurrent();
            if (previous != null && previous != device && !SharesUserClassBelow(device, previous, currentType))
                previous.MakeCurrent();
        }

        // Returns true if the two devices share a user class below currentType. Only a class declared outside the
        // Input System, such as MyGyro, can declare its own .current. Input System classes, such as AndroidGyroscope,
        // can't. A class generated for a precompiled layout doesn't count as a user class. For more information, refer
        // to GetClassOfLayout().
        private bool SharesUserClassBelow(InputDevice device, InputDevice other, Type currentType)
        {
            for (var type = GetClassOfLayout(device); type != currentType; type = type.BaseType)
            {
                if (type.Assembly != typeof(InputDevice).Assembly && type.IsInstanceOfType(other))
                    return true;
            }
            return false;
        }

        // True if no other device of the type was made current after this one: it's .current of its type. For a
        // removed device, the question is whether it was .current. For a new device, whether the add made it current.
        private bool IsLastMadeCurrent(InputDevice device, Type currentType)
        {
            for (var i = 0; i < m_DevicesCount; ++i)
            {
                var other = m_Devices[i];
                if (currentType.IsInstanceOfType(other) && other.m_MadeCurrentOrder > device.m_MadeCurrentOrder)
                    return false;
            }
            return true;
        }

        // Called when .current of the type is null again. The rules read a stamp as "made current since .current was
        // last null", so old stamps would hide that .current is null.
        private void ClearMadeCurrentOrder(Type currentType)
        {
            for (var i = 0; i < m_DevicesCount; ++i)
            {
                if (currentType.IsInstanceOfType(m_Devices[i]))
                    m_Devices[i].m_MadeCurrentOrder = 0;
            }
        }

        // Returns true if the device becomes current when it's added or its usage changes. A device that has a control
        // that isn't noisy always becomes current. A device whose controls are all noisy, such as a sensor, becomes
        // current only if .current of its type is null, because noise isn't a sign of use.
        // The loop treats .current as set if another device of the type has a stamp, because removing the current
        // device makes the next device of the type current. A MakeCurrent() override that doesn't call the base
        // method leaves .current null, so its device doesn't count. Refer to ClearMadeCurrentOrder().
        private bool ShouldMakeCurrentAutomatically(InputDevice device)
        {
            if (!AreAllControlsNoisy(device))
                return true;

            var currentType = GetTypeOwningCurrent(device);
            for (var i = 0; i < m_DevicesCount; ++i)
            {
                var other = m_Devices[i];
                if (other != device && currentType.IsInstanceOfType(other) && other.m_MadeCurrentOrder > 0)
                    return false;
            }
            return true;
        }

        // InputDevice.noisy is true if any control is noisy, so this method checks every control that has no children.
        internal static bool AreAllControlsNoisy(InputDevice device)
        {
            var haveControl = false;
            var controls = device.allControls;
            for (var i = 0; i < controls.Count; ++i)
            {
                if (controls[i].children.Count > 0)
                    continue;
                if (!controls[i].noisy)
                    return false;
                haveControl = true;
            }
            return haveControl;
        }

        // The class that has .current. For a sensor, it's the Input System class that derives directly from Sensor, such
        // as Gyroscope for AndroidGyroscope. Other devices, including sensor classes declared outside the Input System, use
        // their own class, because those classes can declare .current on any class.
        private static Type GetTypeOwningCurrent(InputDevice device)
        {
            var type = device.GetType();
            if (device is Sensor)
            {
                var belowSensor = type;
                while (belowSensor != typeof(Sensor) && belowSensor.BaseType != typeof(Sensor))
                    belowSensor = belowSensor.BaseType;
                if (belowSensor.Assembly == typeof(Sensor).Assembly)
                    return belowSensor;
            }
            return type;
        }
    }
}
