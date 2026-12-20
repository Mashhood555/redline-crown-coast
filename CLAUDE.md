# REDLINE — Crown Coast

## Project Overview
An original open-world arcade-simulation driving game set in a fictional
coastal region called Crown Coast.

Developed as the third game in an Erasmus Mundus REPLAY Game Design
portfolio, demonstrating vehicle physics, environmental construction,
simulation, exploration and racing systems.

## Technology
- Unity 6.6 (6000.6.10f1)
- Universal Render Pipeline (URP)
- C#
- TextMeshPro
- Unity Input System
- Unity MCP
- Blender for 3D asset preparation
- macOS Apple Silicon
- Git and GitHub

## Development Environment
- MacBook Air M5
- 16 GB unified memory
- 512 GB SSD
- Target: 60 FPS at 1080p, subject to profiling

## Mandatory Development Rules
- NEVER spawn sub-agents or delegate tasks to other agents.
- Use Unity 6.6-compatible APIs.
- Never use deprecated FindObjectOfType.
- Prefer serialized references over runtime object searches.
- Keep scripts modular, readable and appropriately commented.
- Store gameplay scripts under Assets/Scripts/ in the Unity project.
- Avoid unnecessary abstractions and excessive script fragmentation.
- Do not rewrite working systems without a clear reason.
- Implement only the requested development stage.
- Do not introduce unrequested features or dependencies.
- Inspect existing project structure before making changes.
- Never install paid packages.
- Never expose credentials, tokens or private configuration.
- Keep responses concise and implementation-focused.
- Do not repeatedly scan unrelated project files.

## Unity MCP Rules
- Use Unity MCP for editor operations where appropriate.
- Always pass component_name when modifying component properties.
- Verify scene references after creating or modifying objects.
- Save modified scenes and prefabs.
- Inspect Unity Console after implementation.
- Resolve errors introduced by your changes.
- Test functionality in Play Mode where possible.
- Do not claim successful testing without actually testing.
- Clearly report anything requiring manual verification.
- If MCP is unavailable, report the limitation.

## Architecture
Organize scripts by responsibility:

Assets/Scripts/
    Vehicle/
    Camera/
    World/
    Traffic/
    Events/
    UI/
    Audio/
    GameManager/
    Editor/

Create directories and systems only when needed.

Use ScriptableObjects for reusable configurations where beneficial.
Separate gameplay logic, presentation, input and configuration.
Keep important tuning parameters accessible in the Inspector.

## Vehicle Design
- Rigidbody-based vehicle physics.
- Four WheelColliders.
- Rear-wheel-drive sports coupe.
- Engine torque curve and automatic transmission.
- Speed-sensitive steering.
- Suspension and anti-roll behaviour.
- Front and rear braking.
- Handbrake and controlled drifting.
- Configurable traction and stability assistance.
- Accurate visual wheel rotation and steering.
- Apply physics forces in FixedUpdate.
- Prioritize responsive, convincing driving feel.

## Camera Design
- Smooth third-person chase camera.
- First-person cockpit camera.
- Camera collision handling.
- Switch views using C.
- Smooth behaviour during acceleration and cornering.

## Controls
- W: Accelerate
- S: Brake / Reverse
- A/D: Steering
- Space: Handbrake
- C: Switch camera
- R: Reset vehicle
- Escape: Pause

## World Design
Crown Coast is one continuous, explorable coastal region.

Four interconnected environments:
- Modern coastal city
- Mountain pass
- Coastal highway
- Industrial district

Initial targets:
- Approximately 2 x 2 km terrain.
- Approximately 6-8 km of connected roads.
- Multiple routes and meaningful exploration.
- Mediterranean-inspired realistic scenery.
- No artificial loading between districts.

Prioritize quality and navigability over unnecessary map size.

## Gameplay
- Free roaming.
- Speed traps.
- Drift zones.
- Checkpoint sprints.
- Personal-best records.
- Speedometer, RPM and gear display.
- Engine, tire and environmental audio.
- Basic traffic only after core systems are stable.

## Performance
- Optimize for Apple Silicon and 16 GB unified memory.
- Prefer efficient URP-compatible materials.
- Use LODs, instancing and culling where beneficial.
- Avoid expensive unnecessary real-time effects.
- Avoid per-frame object searches and allocations.
- Prefer editor-time generation for static environments.
- Profile before making major optimization decisions.
- Avoid oversized textures and unnecessary geometry.

## Blender and Asset Pipeline
- Prefer existing legally licensed assets.
- Use Blender Python automation where appropriate.
- Preserve original downloaded models.
- Work on copies when modifying source assets.
- Prefer explicit FBX exports for Unity.
- Maintain correct scale, orientation and pivot positions.
- Use one Unity unit per metre.
- Never assume a free asset is redistributable.
- Document third-party assets in ASSET_CREDITS.md.
- Keep restricted assets out of Git tracking.
- Never use ripped or unauthorized game assets.

## Git Rules
- This is a public GitHub portfolio repository.
- Keep CLAUDE.md public.
- Require Git checkpoints before major development stages.
- Never commit or push without explicit user authorization.
- Never force-push or discard user changes.
- Never modify .gitignore to bypass asset restrictions.
- Preserve Unity .meta files.
- Do not commit generated caches or build directories.

## Development Priorities
1. Vehicle foundation and driving feel.
2. Connected open-world environment.
3. Driving refinement, cameras and audio.
4. Gameplay challenges and HUD.
5. Optimization, presentation and release.

Do not implement future stages prematurely.

## Completion Reports
After each implementation task, briefly report:
- What was implemented.
- Files created or modified.
- Unity Console errors and warnings.
- Tests actually performed.
- Remaining limitations.
- Manual testing instructions.

Stop after completing the requested task.
