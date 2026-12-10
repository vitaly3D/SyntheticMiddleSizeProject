namespace UnityEngine.InputSystem
{
    /// <summary>
    /// Provides lookups between devices that are interfaces of the same composite, such as a gamepad and its
    /// motion sensors.
    /// </summary>
    /// <remarks>
    /// The interfaces of one composite share a non-zero <see cref="InputDeviceDescription.compositeId"/>.
    /// Lookups scan <see cref="InputSystem.devices"/>, hence their cost grows linearly with the number of devices.
    /// </remarks>
    internal static class InputDeviceInterfaces
    {
        /// <summary>
        /// Checks whether a device carries a composite id.
        /// </summary>
        /// <remarks>
        /// A backend that reports composites sets the id on every interface.
        /// </remarks>
        /// <param name="device">Device to check.</param>
        /// <returns>`true` if the device's <see cref="InputDeviceDescription.compositeId"/> is non-zero.
        /// Otherwise, `false`.</returns>
        public static bool HasCompositeId(this InputDevice device)
        {
            return device.compositeId != 0;
        }

        /// <summary>
        /// Looks for the first interface of a given type in the composite that a device belongs to.
        /// </summary>
        /// <remarks>
        /// The result can be <paramref name="device"/> itself if it is of type <typeparamref name="TDevice"/>.
        /// </remarks>
        /// <param name="device">Any interface of the composite.</param>
        /// <param name="result">The first matching interface in <see cref="InputSystem.devices"/> order. `null` if
        /// there is none.</param>
        /// <typeparam name="TDevice">Type of the interface, such as <see cref="Gyroscope"/>.</typeparam>
        /// <returns>`true` if an interface was found. `false` if the device has no composite id, or its composite has
        /// no such interface.</returns>
        public static bool TryGetDeviceInterface<TDevice>(this InputDevice device, out TDevice result)
            where TDevice : InputDevice
        {
            result = null;
            if (!device.HasCompositeId())
                return false;

            foreach (var other in InputSystem.devices)
            {
                if (other is TDevice match && other.compositeId == device.compositeId)
                {
                    result = match;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Checks whether a device is an interface of a given composite.
        /// </summary>
        /// <param name="device">Device to check.</param>
        /// <param name="compositeId">Id of the composite. Zero matches nothing.</param>
        /// <returns>`true` if <paramref name="compositeId"/> is non-zero and equals the device's
        /// <see cref="InputDeviceDescription.compositeId"/>. Otherwise, `false`.</returns>
        public static bool HasCompositeId(this InputDevice device, int compositeId)
        {
            return device.HasCompositeId() && device.compositeId == compositeId;
        }
    }
}
