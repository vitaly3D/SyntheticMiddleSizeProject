using System.IO;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngineInternal.Input;

namespace UnityEngine.InputSystem.LowLevel
{
    // Writes events in a form that does not depend on the in-memory header, and reads them back into it.
    internal static unsafe class InputEventEncoding
    {
        // The header of the earlier in-memory layout, which version 1 traces stored as raw memory.
        const int k_EarlierHeaderSize = 20;
        const int k_EarlierHardResetOffset = 8;

        public static void Write(BinaryWriter writer, InputEvent* eventPtr)
        {
            var nativeEvent = (NativeInputEvent*)eventPtr;
            var payloadSize = eventPtr->sizeInBytes - InputEvent.kBaseEventSize;
            writer.Write((int)nativeEvent->type);
            writer.Write(nativeEvent->deviceId);
            writer.Write(nativeEvent->eventId);
            writer.Write(nativeEvent->time);
            // The sample time, which the in-memory header does not carry yet.
            writer.Write(double.NaN);

            // A reset in the earlier, header-sized layout carries its flag inside the time.
            if (eventPtr->type == DeviceResetEvent.Type && payloadSize == 0)
            {
                writer.Write(sizeof(bool));
                writer.Write(DeviceResetEvent.IsHardReset(eventPtr));
                return;
            }

            writer.Write((int)payloadSize);

            var payload = new byte[payloadSize];
            fixed(byte* payloadPtr = payload)
            {
                UnsafeUtility.MemCpy(payloadPtr, (byte*)eventPtr + InputEvent.kBaseEventSize, payloadSize);
            }
            writer.Write(payload);
        }

        public static byte[] Read(BinaryReader reader)
        {
            var type = reader.ReadInt32();
            var deviceId = reader.ReadUInt16();
            var eventId = reader.ReadInt32();
            var time = reader.ReadDouble();
            reader.ReadDouble(); // The sample time, which the in-memory header does not carry yet.
            var payloadSize = reader.ReadInt32();
            if (payloadSize < 0 || payloadSize > ushort.MaxValue - InputEvent.kBaseEventSize)
                throw new IOException($"Event payload size {payloadSize} is out of range");

            var payload = reader.ReadBytes(payloadSize);
            if (payload.Length != payloadSize)
                throw new EndOfStreamException();

            return Compose(type, deviceId, eventId, time, payload);
        }

        // Converts an event in the earlier in-memory layout, as a version 1 trace stored it.
        public static byte[] FromEarlierLayout(byte[] earlierEvent)
        {
            if (earlierEvent.Length < k_EarlierHeaderSize)
                throw new IOException($"Event of {earlierEvent.Length} bytes is smaller than its header");

            fixed(byte* earlierPtr = earlierEvent)
            {
                var type = *(int*)earlierPtr;
                var deviceId = *(ushort*)(earlierPtr + 6);
                var time = *(double*)(earlierPtr + 8);
                var eventId = *(int*)(earlierPtr + 16);

                byte[] payload;
                if (type == DeviceResetEvent.Type && earlierEvent.Length == k_EarlierHeaderSize)
                {
                    // The earlier layout stored hardReset inside the time.
                    payload = new[] { earlierPtr[k_EarlierHardResetOffset] != 0 ? (byte)1 : (byte)0 };
                }
                else
                {
                    payload = new byte[earlierEvent.Length - k_EarlierHeaderSize];
                    fixed(byte* payloadPtr = payload)
                    {
                        UnsafeUtility.MemCpy(payloadPtr, earlierPtr + k_EarlierHeaderSize, payload.Length);
                    }
                }

                return Compose(type, deviceId, eventId, time, payload);
            }
        }

        static byte[] Compose(int type, ushort deviceId, int eventId, double time, byte[] payload)
        {
            // An earlier-layout event near the size limit can outgrow it under a larger header.
            if (payload.Length > ushort.MaxValue - InputEvent.kBaseEventSize)
                throw new IOException($"Event payload of {payload.Length} bytes does not fit the event header's size field");

            var bytes = new byte[InputEvent.kBaseEventSize + payload.Length];
            fixed(byte* eventPtr = bytes)
            {
                var nativeEvent = (NativeInputEvent*)eventPtr;
                nativeEvent->type = (NativeInputEventType)type;
                nativeEvent->sizeInBytes = (ushort)bytes.Length;
                nativeEvent->deviceId = deviceId;
                nativeEvent->eventId = eventId;
                nativeEvent->time = time;
                fixed(byte* payloadPtr = payload)
                {
                    UnsafeUtility.MemCpy(eventPtr + InputEvent.kBaseEventSize, payloadPtr, payload.Length);
                }
            }

            return bytes;
        }
    }
}
