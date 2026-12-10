using System.Runtime.InteropServices;
using UnityEngine.InputSystem.Utilities;

namespace UnityEngine.InputSystem.LowLevel
{
    /// <summary>
    /// Sets every RGB light on the device to one color.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = kSize)]
    internal struct SetLightColorCommand : IInputDeviceCommandInfo
    {
        public static FourCC Type { get { return new FourCC('L', 'C', 'L', 'R'); } }

        internal const int kSize = InputDeviceCommand.kBaseCommandSize + 3;

        [FieldOffset(0)]
        public InputDeviceCommand baseCommand;

        [FieldOffset(InputDeviceCommand.kBaseCommandSize)]
        public byte red;

        [FieldOffset(InputDeviceCommand.kBaseCommandSize + 1)]
        public byte green;

        [FieldOffset(InputDeviceCommand.kBaseCommandSize + 2)]
        public byte blue;

        public FourCC typeStatic
        {
            get { return Type; }
        }

        public static SetLightColorCommand Create(Color color)
        {
            // Same conversion as DualShockHIDOutputReport.SetColor
            return new SetLightColorCommand
            {
                baseCommand = new InputDeviceCommand(Type, kSize),
                red = (byte)Mathf.Clamp(color.r * 255, 0, 255),
                green = (byte)Mathf.Clamp(color.g * 255, 0, 255),
                blue = (byte)Mathf.Clamp(color.b * 255, 0, 255)
            };
        }
    }
}
