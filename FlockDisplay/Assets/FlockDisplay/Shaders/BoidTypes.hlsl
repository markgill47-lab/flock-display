#ifndef FLOCK_BOID_TYPES_INCLUDED
#define FLOCK_BOID_TYPES_INCLUDED

// Shared by BoidSim.compute and BoidPoints.shader.
// Layouts must match FlockController.Boid / FlockController.SpeciesParams in C#.

#define MAX_SPECIES 8

struct Boid            // 32 bytes
{
    float3 position;
    uint   species;
    float3 velocity;
    uint   pad;      // random identity that travels with the boid, never 0 once set. The draw shader turns it into a size.
};

struct SpeciesParams   // 48 bytes
{
    float perceptionRadius;
    float separationRadius;
    float minSpeed;
    float maxSpeed;
    float maxForce;
    float visionCosine;
    float separationWeight;
    float cohesionWeight;
    float alignmentWeight;
    float baseHue;
    uint  populationEnd;   // one past the last boid index of this species at launch
    uint  pad;
};

#endif
