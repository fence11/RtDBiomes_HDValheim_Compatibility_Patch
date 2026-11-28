### 1.2.0

- Morgnar's ValheimSeasons support: with HD Valheim installed, RtDBiomes leaves could turn blocky in Seasons' seasonal looks. Seasons saves its seasonal textures by texture name, so RtDBiomes' textures called `diffuse` could get a seasonal texture made from HD Valheim's `diffuse`. When RtDBiomes, HD Valheim and Seasons are all installed, RtDBiomes textures get unique names (e.g. `diffuse@Oak1_RtD`)
- RtDBiomes and HD Valheim Textures are now optional dependencies, like Seasons. Fixes run only when RtDBiomes and HD Valheim are both installed. RtDBiomes + Seasons needs no fix. The log says which fixes are applied and why others are not needed
- The `rtdhd_tree` command is always available, even when no fix is needed

### 1.1.0

- Fix broken link to [**Willybach's HD Valheim Textures**](https://www.nexusmods.com/valheim/mods/1030) in README

### 1.0.9

- Changed icon

### 1.0.8

- Quieter log: the per-object "Skipping …" lines (500+ per start) now only show at Debug level. The summary and check lines are unchanged
- The `rtdhd_tree` console command is registered once instead of on every menu and world load

### 1.0.7

- Fixed RtDBiomes prefabs still being missed: in game, most of them already sit under a container object, and the fix only accepted prefabs without a parent. That silently dropped about 500 of the 617 prefabs, including both Red Oaks. Every prefab loaded by path is now accepted
- The log now shows how many prefabs were loaded and which objects they sit under

### 1.0.6

- Fixed Red Oak still getting HD textures: Unity's bundle asset list returned only 111 of RtDBiomes' 617 prefabs, and both Red Oak prefabs were missing. Every prefab is now loaded by its path, so all RtDBiomes tree materials are known
- RtDBiomes prefabs are now matched by object instead of by name, so a vanilla prefab with the same name keeps its HD textures

### 1.0.5

- Fixed Red Oak leaves and bark still getting HD Valheim's `diffuse` texture. The trees use runtime copies of their materials (`... (Instance)`), which the fix didn't recognise. RtDBiomes materials and their copies are now also recognised by name. Names that vanilla objects also use are left out, so those vanilla objects keep their HD textures
- The check after loading now covers every loaded RtDBiomes material, including copies

### 1.0.4

- `rtdhd_tree` now finds whatever your view passes through, even objects without a network component or with broken bounds
- `rtdhd_tree <name>` logs up to 10 objects within 150m whose name contains `<name>` (e.g. `rtdhd_tree Oak`)
- The log now also includes components, LOD group settings, mesh size and bounds, and the shadow and layer settings

### 1.0.3

- Added console command `rtdhd_tree`: look at a tree and run it to write everything that tree renders with (meshes, materials, shaders, textures) to the log

### 1.0.2

- Fixed the patch having no effect: it now collects the materials and textures the RtDBiomes prefabs actually use. Unity's bundle asset list left most of them out, including every tree leaf material
- Vanilla materials that share a name with an RtDBiomes material get HD textures again

### 1.0.1

- Protects RtDBiomes prefabs and textures as well as materials, so copies of RtDBiomes materials are covered too
- Vanilla materials that share a name with an RtDBiomes material still get HD textures
- Added info, warning and error logs, plus a check after loading that reports any RtDBiomes material still using an HD texture
- Errors no longer stop the game: on any problem the fix logs it and lets HD Valheim carry on

### 1.0.0

- Initial release
