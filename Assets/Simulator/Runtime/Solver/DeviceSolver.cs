using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace ThermalAirflow
{
    /// <summary>What a device is doing right now, matching Status in Devices.compute.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceStatus
    {
        /// <summary>W into the air, °C felt by the thermostat, °C leaving an AC, and J since the start. Cooling is negative.</summary>
        public float Power, Sensed, Supply, Delivered;
        float remainder, a, b, c;
    }

    /// <summary>Runs air conditioners and heaters. Air conditioners come first in every list, then heat sources.</summary>
    public sealed class DeviceSolver : IDisposable
    {
        const float Band = 1f;

        [StructLayout(LayoutKind.Sequential)]
        struct Device
        {
            public int SenseFirst, SenseCount, OutFirst, OutCount;
            public int Mode;
            public float Capacity, Target, Band, Flow, Water, Response, Unused;
        }

        readonly ComputeShader shader;
        readonly GridBuffers buffers;
        readonly Apartment apartment;
        readonly ComputeBuffer devices, cells, status;
        readonly Device[] data;
        readonly List<FixedFace>[] unitFaces;

        public int Count => data.Length;

        public DeviceSolver(ComputeShader shader, GridBuffers buffers, Apartment apartment)
        {
            this.shader = shader;
            this.buffers = buffers;
            this.apartment = apartment;
            VoxelGrid grid = buffers.Grid;
            int units = apartment.airConditioners.Count;
            data = new Device[units + apartment.heatSources.Count];
            unitFaces = new List<FixedFace>[units];
            var listed = new List<uint>();
            (int first, int count) Add(List<int> found)
            {
                int first = listed.Count;
                foreach (int cell in found) listed.Add((uint)cell);
                return (first, found.Count);
            }
            for (int i = 0; i < data.Length; i++)
            {
                List<int> sense = new(), outlet = new();
                if (i < units)
                {
                    unitFaces[i] = new List<FixedFace>();
                    apartment.airConditioners[i].AddFaces(grid, unitFaces[i], sense, outlet);
                }
                else
                {
                    HeatSource source = apartment.heatSources[i - units];
                    outlet = source.FreeCells(grid);
                    if (source.thermostat) sense.Add(source.SensorCell(grid));
                    else sense = outlet;
                }
                (data[i].SenseFirst, data[i].SenseCount) = Add(sense);
                (data[i].OutFirst, data[i].OutCount) = Add(outlet);
            }

            devices = new ComputeBuffer(Mathf.Max(1, data.Length), Marshal.SizeOf<Device>());
            cells = new ComputeBuffer(Mathf.Max(1, listed.Count), 4);
            if (listed.Count > 0) cells.SetData(listed);
            status = new ComputeBuffer(Mathf.Max(1, data.Length), Marshal.SizeOf<DeviceStatus>());
            status.SetData(new DeviceStatus[Mathf.Max(1, data.Length)]);
            ApplySettings();
        }

        /// <summary>Takes changed modes, targets and capacities from the apartment. Positions need a new grid.</summary>
        public void ApplySettings()
        {
            int units = apartment.airConditioners.Count;
            for (int i = 0; i < data.Length; i++)
            {
                ref Device d = ref data[i];
                if (i < units)
                {
                    AirConditioner unit = apartment.airConditioners[i];
                    bool runs = unit.mode != DeviceMode.Off && unit.flow > 0;
                    d.Mode = runs ? (int)unit.mode : (int)DeviceMode.Off;
                    d.Capacity = unit.Capacity(apartment.outdoorTemperature);
                    d.Target = unit.target;
                    d.Band = Band;
                    d.Flow = unit.flow / 3600f;
                    // A unit that is switched off has no airflow, so it can't deliver what is left of its power.
                    d.Response = runs ? unit.response : 0;
                }
                else
                {
                    HeatSource source = apartment.heatSources[i - units];
                    d.Mode = source.on ? (int)DeviceMode.Heat : (int)DeviceMode.Off;
                    d.Capacity = source.watts;
                    d.Target = source.target;
                    d.Band = source.thermostat ? Band : 0;
                    d.Water = source.water;
                    d.Response = source.response;
                }
            }
            if (data.Length > 0) devices.SetData(data);
        }

        /// <summary>Faces of every fan and air conditioner that is switched on.</summary>
        public List<FixedFace> Faces()
        {
            var faces = new List<FixedFace>();
            foreach (Fan fan in apartment.fans) if (fan.on && fan.flow > 0) fan.AddFaces(buffers.Grid, faces);
            for (int i = 0; i < unitFaces.Length; i++)
            {
                AirConditioner unit = apartment.airConditioners[i];
                if (unit.mode == DeviceMode.Off || unit.flow <= 0) continue;
                unitFaces[i].Clear();
                unit.AddFaces(buffers.Grid, unitFaces[i], new List<int>(), new List<int>());
                faces.AddRange(unitFaces[i]);
            }
            return faces;
        }

        /// <summary>Call right before the air carries its heat along, so both use the same speeds.</summary>
        public void Step(float dt)
        {
            if (data.Length == 0) return;
            buffers.SetGrid(shader);
            shader.SetFloat("_DeltaTime", dt);
            shader.SetFloat("_HeatCapacity", Air.HeatCapacity);
            shader.SetInt("_DeviceCount", data.Length);
            shader.SetBuffer(0, "_Devices", devices);
            shader.SetBuffer(0, "_DeviceCells", cells);
            shader.SetBuffer(0, "_Status", status);
            shader.SetBuffer(0, "_StateInPlace", buffers.State);
            shader.Dispatch(0, 1, 1, 1);
        }

        public void RequestStatus(Action<DeviceStatus[]> done) => AsyncGPUReadback.Request(status, r =>
            done(r.hasError ? null : r.GetData<DeviceStatus>().ToArray()));

        /// <summary>Waits for the GPU. For tests in the Editor.</summary>
        public DeviceStatus[] ReadStatus()
        {
            var result = new DeviceStatus[Mathf.Max(1, data.Length)];
            status.GetData(result);
            return result;
        }

        public void Dispose()
        {
            devices.Release();
            cells.Release();
            status.Release();
        }
    }
}
