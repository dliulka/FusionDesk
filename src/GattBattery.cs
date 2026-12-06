using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace FusionDesk
{
    /// <summary>
    /// The charge of the Bluetooth LE devices that offer the standard Battery Service: the Battery Level characteristic is a
    /// percentage. Many keyboards, mice and headsets offer it, and Windows reads it the same way for its own settings. The
    /// characteristic has no charging flag, so these readings never say "charging".
    /// </summary>
    static class GattBattery
    {
        /// <summary>The devices that answer with a charge; a device that fails is left out and the others stay.</summary>
        public static List<DeviceCharge> Read()
        {
            var list = new List<DeviceCharge>();
            var devices = DeviceBatteries.Await(DeviceInformation.FindAllAsync(GattDeviceService.GetDeviceSelectorFromUuid(GattServiceUuids.Battery)), 10);
            foreach (var info in devices)
            {
                try
                {
                    int? percent = ReadLevel(info.Id);
                    if (percent == null) continue;
                    list.Add(new DeviceCharge
                    {
                        Name = string.IsNullOrWhiteSpace(info.Name) ? "Bluetooth device" : info.Name,
                        Percent = percent.Value,
                        Charging = false,
                    });
                }
                catch (Exception)
                {
                    // this device is left out; the next one is still read
                }
            }
            return list;
        }

        /// <summary>The first Battery Level of a device, in percent; null when the device does not give one.</summary>
        static int? ReadLevel(string id)
        {
            var service = DeviceBatteries.Await(GattDeviceService.FromIdAsync(id), 8);
            if (service == null) return null;
            try
            {
                var found = DeviceBatteries.Await(service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel), 8);
                if (found.Status != GattCommunicationStatus.Success || found.Characteristics.Count == 0) return null;
                var read = DeviceBatteries.Await(found.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Uncached), 8);
                if (read.Status != GattCommunicationStatus.Success || read.Value.Length == 0) return null;
                var bytes = new byte[read.Value.Length];
                DataReader.FromBuffer(read.Value).ReadBytes(bytes);
                int level = bytes[0];
                return level <= 100 ? level : (int?)null;
            }
            finally
            {
                // the connection to the device is released with the service
                service.Dispose();
            }
        }
    }
}
