using UnityEngine;

namespace ThermalAirflow
{
    public static class Air
    {
        /// <summary>kg/m³ and J/kgK near room temperature.</summary>
        public const float Density = 1.2f, SpecificHeat = 1005f;
        public const float HeatCapacity = Density * SpecificHeat;
        public const float Gravity = 9.81f;
        public const float Kelvin = 273.15f;
    }

    /// <summary>Moves heat with the air and makes warm air rise (Boussinesq approximation).</summary>
    public sealed class TemperatureSolver
    {
        readonly ComputeShader shader;
        readonly GridBuffers buffers;
        readonly int transport, buoyancy;
        readonly float reference;

        public float AirChangesPerHour, Outdoors;

        /// <param name="reference">
        /// Temperature of air that neither rises nor sinks, in °C. With a window open this has to be the outdoor
        /// temperature, because the pressure outside is the zero that indoor pressure is measured from.
        /// </param>
        public TemperatureSolver(ComputeShader shader, GridBuffers buffers, float reference)
        {
            this.shader = shader;
            this.buffers = buffers;
            this.reference = reference;
            transport = shader.FindKernel("Transport");
            buoyancy = shader.FindKernel("Buoyancy");
        }

        public static float Expansion(float reference) => Air.Gravity / (reference + Air.Kelvin);

        /// <summary>Call before the air moves, while its volume still balances.</summary>
        public void MoveHeat(float dt)
        {
            Prepare(dt);
            shader.SetFloat("_LeakRate", AirChangesPerHour / 3600f);
            shader.SetFloat("_Outdoors", Outdoors);
            shader.SetBuffer(transport, "_Cells", buffers.Cells);
            shader.SetBuffer(transport, "_State", buffers.State);
            shader.SetBuffer(transport, "_Viscosity", buffers.Viscosity);
            shader.SetBuffer(transport, "_StateOut", buffers.StateNext);
            Dispatch(transport);
            buffers.SwapState();
        }

        /// <summary>Call between moving the air and solving the pressure.</summary>
        public void LiftWarmAir(float dt)
        {
            Prepare(dt);
            shader.SetFloat("_Expansion", Expansion(reference));
            shader.SetFloat("_Reference", reference);
            shader.SetBuffer(buoyancy, "_Cells", buffers.Cells);
            shader.SetBuffer(buoyancy, "_State", buffers.State);
            shader.SetBuffer(buoyancy, "_StateOut", buffers.StateNext);
            Dispatch(buoyancy);
            buffers.SwapState();
        }

        void Prepare(float dt)
        {
            buffers.SetGrid(shader);
            shader.SetFloat("_DeltaTime", dt);
        }

        void Dispatch(int kernel)
        {
            Vector3Int size = buffers.Grid.Size;
            shader.Dispatch(kernel, (size.x + 3) / 4, (size.y + 3) / 4, (size.z + 3) / 4);
        }
    }
}
