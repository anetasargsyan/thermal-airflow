struct Tracer
{
    float3 position;     // In cells from the grid's corner.
    float age;           // Simulated seconds.
    float3 velocity;     // m/s
    float life;          // Simulated seconds, negative while waiting for a free spot.
    float temperature;   // °C
    float3 unused;
};
