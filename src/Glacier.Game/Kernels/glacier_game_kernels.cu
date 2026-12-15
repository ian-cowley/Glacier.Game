#include "hip_compat.cuh"
#include <stdint.h>

extern "C" {

// Interleaved Position2D (x, y) and Velocity2D (vx, vy) Euler + damping step
__global__ void simulate_particles_2d(
    float* __restrict__ pos,
    float* __restrict__ vel,
    int count,
    float dt,
    float dampFactor,
    float gravityY)
{
    int64_t idx = (int64_t)blockIdx.x * (int64_t)blockDim.x + (int64_t)threadIdx.x;
    if (idx >= (int64_t)count) return;

    int64_t o = idx * 2;
    float vx = vel[o];
    float vy = vel[o + 1] + gravityY * dt;

    pos[o] += vx * dt;
    pos[o + 1] += vy * dt;

    vel[o] = vx * dampFactor;
    vel[o + 1] = vy * dampFactor;
}

// Bounded simulation step with boundary clamp and restitution bounce
__global__ void simulate_particles_bounded_2d(
    float* __restrict__ pos,
    float* __restrict__ vel,
    int count,
    float dt,
    float dampFactor,
    float gravityY,
    float minX,
    float maxX,
    float minY,
    float maxY,
    float restitution)
{
    int64_t idx = (int64_t)blockIdx.x * (int64_t)blockDim.x + (int64_t)threadIdx.x;
    if (idx >= (int64_t)count) return;

    int64_t o = idx * 2;
    float vx = vel[o];
    float vy = vel[o + 1] + gravityY * dt;
    float px = pos[o] + vx * dt;
    float py = pos[o + 1] + vy * dt;

    if (px < minX) { px = minX; vx = -vx * restitution; }
    else if (px > maxX) { px = maxX; vx = -vx * restitution; }

    if (py < minY) { py = minY; vy = -vy * restitution; }
    else if (py > maxY) { py = maxY; vy = -vy * restitution; }

    pos[o] = px;
    pos[o + 1] = py;
    vel[o] = vx * dampFactor;
    vel[o + 1] = vy * dampFactor;
}

// Pack [N, 4] RL observation tensor [x, y, vx, vy] directly in VRAM
__global__ void pack_observations_2d(
    const float* __restrict__ pos,
    const float* __restrict__ vel,
    float* __restrict__ obsOut,
    int count)
{
    int64_t idx = (int64_t)blockIdx.x * (int64_t)blockDim.x + (int64_t)threadIdx.x;
    if (idx >= (int64_t)count) return;

    int64_t o2 = idx * 2;
    int64_t o4 = idx * 4;
    obsOut[o4 + 0] = pos[o2 + 0];
    obsOut[o4 + 1] = pos[o2 + 1];
    obsOut[o4 + 2] = vel[o2 + 0];
    obsOut[o4 + 3] = vel[o2 + 1];
}

// Scatter [N, 2] RL action tensor [vx, vy] directly to VRAM velocity buffer
__global__ void apply_actions_2d(
    const float* __restrict__ actionsIn,
    float* __restrict__ vel,
    int count)
{
    int64_t idx = (int64_t)blockIdx.x * (int64_t)blockDim.x + (int64_t)threadIdx.x;
    if (idx >= (int64_t)count) return;

    int64_t o2 = idx * 2;
    vel[o2 + 0] = actionsIn[o2 + 0];
    vel[o2 + 1] = actionsIn[o2 + 1];
}

}
