// build_male_city.mjs
// Psychoscript (Blender 5.3 / Baku) scene builder for Pillar 19 Phase 0:
// Malé, Maldives coastal island city — 1,000+ buildings via Geometry Nodes instancing.
// Runs inside one warm session: ba --session glacier_city script --timeout_ms 600000 --root <dir> build_male_city.mjs

const cfg = JSON.parse(fs.read('baku/params.json'));
const ROOT_DIR = cfg.root_dir;
const EXPORT_DIR = cfg.export_dir; // baku_export
const CACHE_DIR = cfg.cache_dir;   // cache/*.glb
const OUT_BLEND = cfg.out_blend;
const OUT_WORKBENCH = cfg.out_workbench;
const OUT_SHEET = cfg.out_sheet;

// 1. Reset scene & probe GPU capability.
await ba.session.reset({ width: 1920, height: 1080, fps: 30 });
const info = await ba.session.info({});
const gpuEnabled = Boolean(info && info.gpu && info.gpu.enabled);

const scene = C.scene;
scene.render.engine = gpuEnabled ? 'CYCLES' : 'CYCLES';
scene.cycles.device = gpuEnabled ? 'GPU' : 'CPU';
scene.cycles.use_denoising = true;
scene.cycles.samples = gpuEnabled ? 48 : 20;
scene.cycles.max_bounces = 4;
scene.cycles.diffuse_bounces = 2;
scene.cycles.glossy_bounces = 2;
scene.cycles.transmission_bounces = 2;
scene.cycles.transparent_max_bounces = 4;
scene.view_settings.view_transform = 'AgX';
try { scene.view_settings.look = 'AgX - Medium High Contrast'; } catch (_) {}
scene.view_settings.exposure = -2.45;

// Helper: parse JSON & binary from fs relative to --root.
const meta = JSON.parse(fs.read('baku_export/island_meta.json'));
const rawBin = fs.read_bytes('baku_export/instances_baku.bin');
const instData = new Float32Array(rawBin.buffer, rawBin.byteOffset, Math.floor(rawBin.byteLength / 4));
const stride = meta.instanceFloatStride || 12;
const instCount = Math.floor(instData.length / stride);

// Helper: ensure collection exists.
function getOrCreateCollection(name, hideRender = false, hideViewport = false) {
  let col = D.collections.get(name);
  if (!col) {
    col = D.collections.new(name);
    scene.collection.children.link(col);
  }
  col.hide_render = hideRender;
  col.hide_viewport = hideViewport;
  return col;
}

const envCol = getOrCreateCollection('Environment');
const archCol = getOrCreateCollection('Archetypes', true, true);
const instCol = getOrCreateCollection('CityInstances');

function linkToOnly(ob, col) {
  for (const c of Array.from(ob.users_collection)) c.objects.unlink(ob);
  col.objects.link(ob);
}

// Helper: create solid Principled material.
function makePbrMaterial(name, rgb, metallic = 0.0, roughness = 0.65) {
  const existing = D.materials.get(name);
  if (existing) return existing;
  const mat = D.materials.new(name);
  mat.use_nodes = true;
  const nt = mat.node_tree;
  const bsdf = nt.nodes.get('Principled BSDF');
  if (bsdf) {
    bsdf.inputs.get('Base Color').default_value = [rgb[0], rgb[1], rgb[2], 1.0];
    bsdf.inputs.get('Metallic').default_value = metallic;
    bsdf.inputs.get('Roughness').default_value = roughness;
  }
  return mat;
}

// Helper: wire per-instance color tint on facade_tint* materials.
function wireInstanceTintMaterial(mat) {
  if (!mat || !mat.use_nodes) return;
  const nt = mat.node_tree;
  const bsdf = nt.nodes.get('Principled BSDF');
  if (!bsdf) return;
  const baseSock = bsdf.inputs.get('Base Color');
  if (!baseSock) return;
  // Avoid double wiring.
  if (nt.nodes.get('InstColorAttr')) return;

  const attr = nt.nodes.new('ShaderNodeAttribute');
  attr.name = 'InstColorAttr';
  attr.attribute_type = 'INSTANCER';
  attr.attribute_name = 'inst_color';

  // Mix slight micro-detail noise so walls feel like sun-bleached Malé stucco instead of plastic.
  const texCoord = nt.nodes.new('ShaderNodeTexCoord');
  const noise = nt.nodes.new('ShaderNodeTexNoise');
  noise.inputs.get('Scale').default_value = 0.65;
  noise.inputs.get('Detail').default_value = 4.0;
  nt.links.new(texCoord.outputs.get('Object'), noise.inputs.get('Vector'));

  const mix = nt.nodes.new('ShaderNodeMix');
  mix.data_type = 'RGBA';
  mix.blend_type = 'MULTIPLY';
  mix.inputs.get('Factor').default_value = 0.14;
  nt.links.new(attr.outputs.get('Color'), mix.inputs.get('A'));
  nt.links.new(noise.outputs.get('Color'), mix.inputs.get('B'));
  nt.links.new(mix.outputs.get('Result'), baseSock);

  // Subtle roughness breakup.
  const rMap = nt.nodes.new('ShaderNodeMapRange');
  rMap.inputs.get('From Min').default_value = 0.3;
  rMap.inputs.get('From Max').default_value = 0.7;
  rMap.inputs.get('To Min').default_value = 0.60;
  rMap.inputs.get('To Max').default_value = 0.84;
  nt.links.new(noise.outputs.get('Fac'), rMap.inputs.get('Value'));
  const rSock = bsdf.inputs.get('Roughness');
  if (rSock && mat.name.includes('facade_tint')) {
    nt.links.new(rMap.outputs.get('Result'), rSock);
  }
}

// Helper: create extruded polygon mesh object via bulk.mesh_upload.
async function createExtrudedPoly(name, flatXy, zBottom, zTop, mat, col) {
  const n = Math.floor(flatXy.length / 2);
  const positions = new Float32Array(n * 2 * 3);
  for (let i = 0; i < n; i++) {
    const x = flatXy[i * 2 + 0];
    const y = flatXy[i * 2 + 1];
    // bottom ring: 0..n-1
    positions[i * 3 + 0] = x;
    positions[i * 3 + 1] = y;
    positions[i * 3 + 2] = zBottom;
    // top ring: n..2n-1
    positions[(n + i) * 3 + 0] = x;
    positions[(n + i) * 3 + 1] = y;
    positions[(n + i) * 3 + 2] = zTop;
  }

  // Side quads + fan triangulation from vertex 0 for top/bottom caps (good for concave notch too if ear-clipped).
  const fv = [];
  const fsizes = [];
  // Simple ear-clipping for 2D polygon cap so the concave harbour notch triangulates cleanly.
  const polyArea = (() => {
    let a = 0;
    for (let i = 0; i < n; i++) {
      const j = (i + 1) % n;
      a += flatXy[i * 2] * flatXy[j * 2 + 1] - flatXy[j * 2] * flatXy[i * 2 + 1];
    }
    return a * 0.5;
  })();
  const ccw = polyArea >= 0;

  function cross2(ax, ay, bx, by, cx, cy) {
    return (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
  }
  function pointInTri(px, py, ax, ay, bx, by, cx, cy) {
    const c1 = cross2(ax, ay, bx, by, px, py);
    const c2 = cross2(bx, by, cx, cy, px, py);
    const c3 = cross2(cx, cy, ax, ay, px, py);
    const hasNeg = (c1 < 0) || (c2 < 0) || (c3 < 0);
    const hasPos = (c1 > 0) || (c2 > 0) || (c3 > 0);
    return !(hasNeg && hasPos);
  }

  const idxList = [];
  for (let i = 0; i < n; i++) idxList.push(ccw ? i : (n - 1 - i));
  const tris = [];
  let guard = 0;
  while (idxList.length > 3 && guard < n * n + 10) {
    guard++;
    let earFound = false;
    const m = idxList.length;
    for (let i = 0; i < m; i++) {
      const i0 = idxList[(i - 1 + m) % m];
      const i1 = idxList[i];
      const i2 = idxList[(i + 1) % m];
      const ax = flatXy[i0 * 2], ay = flatXy[i0 * 2 + 1];
      const bx = flatXy[i1 * 2], by = flatXy[i1 * 2 + 1];
      const cx = flatXy[i2 * 2], cy = flatXy[i2 * 2 + 1];
      if (cross2(ax, ay, bx, by, cx, cy) <= 1e-6) continue;
      let contains = false;
      for (let k = 0; k < m; k++) {
        const ik = idxList[k];
        if (ik === i0 || ik === i1 || ik === i2) continue;
        if (pointInTri(flatXy[ik * 2], flatXy[ik * 2 + 1], ax, ay, bx, by, cx, cy)) {
          contains = true;
          break;
        }
      }
      if (!contains) {
        tris.push([i0, i1, i2]);
        idxList.splice(i, 1);
        earFound = true;
        break;
      }
    }
    if (!earFound) break;
  }
  if (idxList.length === 3) tris.push([idxList[0], idxList[1], idxList[2]]);

  // Top cap (+Z normal)
  for (const t of tris) {
    fv.push(n + t[0], n + t[1], n + t[2]);
    fsizes.push(3);
  }
  // Bottom cap (-Z normal)
  for (const t of tris) {
    fv.push(t[0], t[2], t[1]);
    fsizes.push(3);
  }
  // Side walls
  for (let i = 0; i < n; i++) {
    const j = (i + 1) % n;
    const a = ccw ? i : j;
    const b = ccw ? j : i;
    fv.push(a, b, n + b, n + a);
    fsizes.push(4);
  }

  const mesh = D.meshes.new(name + '_Mesh');
  const ob = D.objects.new(name, mesh);
  col.objects.link(ob);
  await bulk.mesh_upload({
    object: ob.name,
    positions,
    face_vertices: new Int32Array(fv),
    face_sizes: new Int32Array(fsizes)
  });
  if (mat) ob.data.materials.append(mat);
  return ob;
}

// 2. Tropical afternoon Nishita Sky + Sun.
const world = D.worlds.get('World') || D.worlds.new('World');
scene.world = world;
world.use_nodes = true;
const wnt = world.node_tree;
wnt.nodes.clear();
const wOut = wnt.nodes.new('ShaderNodeOutputWorld');
const wBg = wnt.nodes.new('ShaderNodeBackground');
wBg.inputs.get('Strength').default_value = 0.42;
const sky = wnt.nodes.new('ShaderNodeTexSky');
try { sky.sky_type = 'NISHITA'; } catch (_) {}
sky.sun_disc = true;
sky.sun_elevation = 22.0 * Math.PI / 180;
sky.sun_rotation = (meta.sunAzimuthDeg || 222) * Math.PI / 180;
try { sky.air_density = 1.25; sky.dust_density = 1.05; sky.ozone_density = 2.2; } catch (_) {}
wnt.links.new(sky.outputs.get('Color'), wBg.inputs.get('Color'));
wnt.links.new(wBg.outputs.get('Background'), wOut.inputs.get('Surface'));

// 3. Ocean plane with shallow-turquoise lagoon -> deep-sapphire Indian Ocean gradient + wave bump.
const oceanMat = D.materials.new('Maldives_Ocean');
oceanMat.use_nodes = true;
const ont = oceanMat.node_tree;
const oBsdf = ont.nodes.get('Principled BSDF');
const oCoord = ont.nodes.new('ShaderNodeTexCoord');
const oSep = ont.nodes.new('ShaderNodeSeparateXYZ');
ont.links.new(oCoord.outputs.get('Object'), oSep.inputs.get('Vector'));

// Elliptical radial distance from island center (approx 340m x 240m reef transition).
const divX = ont.nodes.new('ShaderNodeMath'); divX.operation = 'DIVIDE'; divX.inputs[1].default_value = 390.0;
const divY = ont.nodes.new('ShaderNodeMath'); divY.operation = 'DIVIDE'; divY.inputs[1].default_value = 290.0;
const sqX = ont.nodes.new('ShaderNodeMath'); sqX.operation = 'POWER'; sqX.inputs[1].default_value = 2.0;
const sqY = ont.nodes.new('ShaderNodeMath'); sqY.operation = 'POWER'; sqY.inputs[1].default_value = 2.0;
const sumXY = ont.nodes.new('ShaderNodeMath'); sumXY.operation = 'ADD';
const radDist = ont.nodes.new('ShaderNodeMath'); radDist.operation = 'SQRT';

ont.links.new(oSep.outputs.get('X'), divX.inputs[0]);
ont.links.new(oSep.outputs.get('Y'), divY.inputs[0]);
ont.links.new(divX.outputs.get('Value'), sqX.inputs[0]);
ont.links.new(divY.outputs.get('Value'), sqY.inputs[0]);
ont.links.new(sqX.outputs.get('Value'), sumXY.inputs[0]);
ont.links.new(sqY.outputs.get('Value'), sumXY.inputs[1]);
ont.links.new(sumXY.outputs.get('Value'), radDist.inputs[0]);

const oRange = ont.nodes.new('ShaderNodeMapRange');
oRange.clamp = true;
oRange.inputs.get('From Min').default_value = 0.72;
oRange.inputs.get('From Max').default_value = 1.55;
oRange.inputs.get('To Min').default_value = 0.0;
oRange.inputs.get('To Max').default_value = 1.0;

const oRamp = ont.nodes.new('ShaderNodeValToRGB');
oRamp.color_ramp.elements[0].position = 0.0;
oRamp.color_ramp.elements[0].color = [0.06, 0.60, 0.66, 1.0]; // vivid turquoise lagoon
oRamp.color_ramp.elements[1].position = 1.0;
oRamp.color_ramp.elements[1].color = [0.012, 0.085, 0.24, 1.0]; // deep sapphire Indian Ocean
const midStop = oRamp.color_ramp.elements.new(0.42);
midStop.color = [0.025, 0.34, 0.50, 1.0]; // reef drop-off cerulean

ont.links.new(radDist.outputs.get('Value'), oRange.inputs.get('Value'));
ont.links.new(oRange.outputs.get('Result'), oRamp.inputs.get('Fac'));
ont.links.new(oRamp.outputs.get('Color'), oBsdf.inputs.get('Base Color'));
oBsdf.inputs.get('Roughness').default_value = 0.09;
oBsdf.inputs.get('Specular IOR Level').default_value = 0.75;

const wNoise = ont.nodes.new('ShaderNodeTexNoise');
wNoise.inputs.get('Scale').default_value = 0.22;
wNoise.inputs.get('Detail').default_value = 5.0;
wNoise.inputs.get('Roughness').default_value = 0.55;
const wBump = ont.nodes.new('ShaderNodeBump');
wBump.inputs.get('Strength').default_value = 0.06;
wBump.inputs.get('Distance').default_value = 0.15;
ont.links.new(oCoord.outputs.get('Object'), wNoise.inputs.get('Vector'));
ont.links.new(wNoise.outputs.get('Fac'), wBump.inputs.get('Height'));
ont.links.new(wBump.outputs.get('Normal'), oBsdf.inputs.get('Normal'));

const oceanMesh = D.meshes.new('Ocean_Mesh');
const oceanOb = D.objects.new('Ocean', oceanMesh);
envCol.objects.link(oceanOb);
await bulk.mesh_upload({
  object: oceanOb.name,
  positions: new Float32Array([
    -1800, -1800, 0.0,
     1800, -1800, 0.0,
     1800,  1800, 0.0,
    -1800,  1800, 0.0
  ]),
  face_vertices: new Int32Array([0, 1, 2, 3]),
  face_sizes: new Int32Array([4])
});
oceanOb.data.materials.append(oceanMat);

// 4. Submerged coral sand shelf, raised island land mass, piers, and roads.
const sandMat = makePbrMaterial('Coral_Sand', [0.84, 0.80, 0.64], 0.0, 0.92);
const seawallMat = makePbrMaterial('Island_Ground', [0.68, 0.66, 0.61], 0.0, 0.88);
const pierMat = makePbrMaterial('Concrete_Pier', [0.76, 0.75, 0.72], 0.0, 0.82);
const roadMat = makePbrMaterial('Road_Asphalt', [0.16, 0.17, 0.19], 0.0, 0.86);

await createExtrudedPoly('CoralReef', meta.reefXy, -1.6, -0.35, sandMat, envCol);
await createExtrudedPoly('IslandMass', meta.coastlineXy, -1.2, meta.seawallElevationZ, seawallMat, envCol);

// Breakwater piers & harbour quay.
for (const p of (meta.piers || [])) {
  const hx = p.widthX * 0.5, hy = p.depthY * 0.5;
  const rect = [
    p.centerX - hx, p.centerY - hy,
    p.centerX + hx, p.centerY - hy,
    p.centerX + hx, p.centerY + hy,
    p.centerX - hx, p.centerY + hy
  ];
  await createExtrudedPoly('Pier_' + p.name, rect, -0.8, p.topZ, pierMat, envCol);
}

// Merge all road quads into one single mesh object for ultra-light scene graph.
if (meta.roads && meta.roads.length > 0) {
  const rPos = [];
  const rFv = [];
  const rFs = [];
  for (let i = 0; i < meta.roads.length; i++) {
    const r = meta.roads[i];
    const dx = r.endX - r.startX;
    const dy = r.endY - r.startY;
    const len = Math.hypot(dx, dy);
    if (len < 0.2) continue;
    const nx = (-dy / len) * (r.width * 0.5);
    const ny = (dx / len) * (r.width * 0.5);
    const b = rPos.length / 3;
    const z = r.z;
    rPos.push(
      r.startX - nx, r.startY - ny, z,
      r.endX - nx,   r.endY - ny,   z,
      r.endX + nx,   r.endY + ny,   z,
      r.startX + nx, r.startY + ny, z
    );
    rFv.push(b, b + 1, b + 2, b + 3);
    rFs.push(4);
  }
  const rMesh = D.meshes.new('Roads_Mesh');
  const rOb = D.objects.new('Roads', rMesh);
  envCol.objects.link(rOb);
  await bulk.mesh_upload({
    object: rOb.name,
    positions: new Float32Array(rPos),
    face_vertices: new Int32Array(rFv),
    face_sizes: new Int32Array(rFs)
  });
  rOb.data.materials.append(roadMat);
}

// 5. Import 12 Sculta .glb archetypes into per-archetype sub-collections (zero join loss!).
// GeometryNodeCollectionInfo + Instance on Points instances every part cleanly with intact materials.
const archCollections = new Map();
for (const a of meta.archetypes) {
  const before = new Set(Array.from(D.objects).map(o => o.name));
  const glbPath = CACHE_DIR + '\\' + a.glbFile;
  await ba.asset.import({ path: glbPath });
  C.view_layer.update();
  const added = Array.from(D.objects).filter(o => !before.has(o.name));
  const meshes = added.filter(o => o.type === 'MESH');

  const subColName = 'Arch_' + String(a.id).padStart(2, '0') + '_' + a.name;
  const subCol = D.collections.new(subColName);
  archCol.children.link(subCol);

  for (const m of meshes) {
    // Bake parent transform before detaching so part offsets survive intact.
    const mw = Matrix(m.matrix_world);
    m.parent = null;
    m.matrix_world = mw;
    linkToOnly(m, subCol);
    // Wire per-instance tinting on facade_tint materials.
    for (const slot of Array.from(m.material_slots)) {
      if (slot.material && slot.material.name.includes('facade_tint')) {
        wireInstanceTintMaterial(slot.material);
      }
    }
  }
  for (const o of added) {
    if (o.type !== 'MESH') D.objects.remove(o, { do_unlink: true });
  }

  if (meshes.length === 0) continue;
  archCollections.set(a.id, subCol);
}

// 6. Bucket packed Float32Array instances by arch_id & build Geometry Nodes point clouds.
const buckets = new Map();
for (let i = 0; i < instCount; i++) {
  const o = i * stride;
  const aid = Math.round(instData[o + 7]);
  let list = buckets.get(aid);
  if (!list) {
    list = [];
    buckets.set(aid, list);
  }
  list.push(i);
}

let totalInstanced = 0;
for (const [aid, indices] of buckets.entries()) {
  const subCol = archCollections.get(aid);
  if (!subCol || indices.length === 0) continue;

  const n = indices.length;
  totalInstanced += n;
  const pos = new Float32Array(n * 3);
  const rots = new Float32Array(n * 3);
  const scales = new Float32Array(n * 3);
  const colors = new Float32Array(n * 4);

  for (let k = 0; k < n; k++) {
    const o = indices[k] * stride;
    pos[k * 3 + 0] = instData[o + 0];
    pos[k * 3 + 1] = instData[o + 1];
    pos[k * 3 + 2] = instData[o + 2];
    rots[k * 3 + 0] = 0.0;
    rots[k * 3 + 1] = 0.0;
    rots[k * 3 + 2] = instData[o + 3];
    scales[k * 3 + 0] = instData[o + 4];
    scales[k * 3 + 1] = instData[o + 5];
    scales[k * 3 + 2] = instData[o + 6];
    // Convert display sRGB from C# into linear RGB for Blender shaders.
    const toLin = v => Math.pow(Math.max(0, Math.min(1, v)), 2.2);
    colors[k * 4 + 0] = toLin(instData[o + 8]);
    colors[k * 4 + 1] = toLin(instData[o + 9]);
    colors[k * 4 + 2] = toLin(instData[o + 10]);
    colors[k * 4 + 3] = 1.0;
  }

  const pcName = 'InstCloud_' + String(aid).padStart(2, '0');
  const pcMesh = D.meshes.new(pcName + '_Mesh');
  const pcOb = D.objects.new(pcName, pcMesh);
  instCol.objects.link(pcOb);

  // Create point vertices (no faces).
  pcMesh.vertices.add(n);
  pcMesh.vertices.foreach_set('co', pos);
  pcMesh.update();

  // Store per-point attributes for Geometry Nodes.
  const rotAttr = pcMesh.attributes.new('inst_rot', 'FLOAT_VECTOR', 'POINT');
  rotAttr.data.foreach_set('vector', rots);
  const scaleAttr = pcMesh.attributes.new('inst_scale', 'FLOAT_VECTOR', 'POINT');
  scaleAttr.data.foreach_set('vector', scales);
  const colAttr = pcMesh.attributes.new('inst_color', 'FLOAT_COLOR', 'POINT');
  colAttr.data.foreach_set('color', colors);

  // Build Geometry Nodes tree: Collection Info (combined) -> Instance on Points -> Store Named Attribute (INSTANCE inst_color).
  const mod = pcOb.modifiers.new('CityInstances', 'NODES');
  const ng = D.node_groups.new(pcName + '_GN', 'GeometryNodeTree');
  ng.interface.new_socket({ name: 'Geometry', in_out: 'INPUT', socket_type: 'NodeSocketGeometry' });
  ng.interface.new_socket({ name: 'Geometry', in_out: 'OUTPUT', socket_type: 'NodeSocketGeometry' });

  const nIn = ng.nodes.new('NodeGroupInput');
  const nOut = ng.nodes.new('NodeGroupOutput');
  const nColInfo = ng.nodes.new('GeometryNodeCollectionInfo');
  nColInfo.inputs.get('Collection').default_value = subCol;
  nColInfo.transform_space = 'RELATIVE';
  nColInfo.inputs.get('Separate Children').default_value = false;
  nColInfo.inputs.get('Reset Children').default_value = false;

  const nRot = ng.nodes.new('GeometryNodeInputNamedAttribute');
  nRot.data_type = 'FLOAT_VECTOR';
  nRot.inputs.get('Name').default_value = 'inst_rot';

  const nScale = ng.nodes.new('GeometryNodeInputNamedAttribute');
  nScale.data_type = 'FLOAT_VECTOR';
  nScale.inputs.get('Name').default_value = 'inst_scale';

  const nCol = ng.nodes.new('GeometryNodeInputNamedAttribute');
  nCol.data_type = 'FLOAT_COLOR';
  nCol.inputs.get('Name').default_value = 'inst_color';

  const nIop = ng.nodes.new('GeometryNodeInstanceOnPoints');
  ng.links.new(nIn.outputs.get('Geometry'), nIop.inputs.get('Points'));
  ng.links.new(nColInfo.outputs.get('Instances'), nIop.inputs.get('Instance'));
  ng.links.new(nRot.outputs.get('Attribute'), nIop.inputs.get('Rotation'));
  ng.links.new(nScale.outputs.get('Attribute'), nIop.inputs.get('Scale'));

  const nStoreCol = ng.nodes.new('GeometryNodeStoreNamedAttribute');
  nStoreCol.domain = 'INSTANCE';
  nStoreCol.data_type = 'FLOAT_COLOR';
  nStoreCol.inputs.get('Name').default_value = 'inst_color';
  ng.links.new(nIop.outputs.get('Instances'), nStoreCol.inputs.get('Geometry'));
  ng.links.new(nCol.outputs.get('Attribute'), nStoreCol.inputs.get('Value'));

  ng.links.new(nStoreCol.outputs.get('Geometry'), nOut.inputs.get('Geometry'));
  mod.node_group = ng;
}

C.view_layer.update();

// 7. Create a default hero camera for the saved .blend file.
const camData = D.cameras.new('HeroCam');
camData.lens = 32;
camData.clip_start = 0.5;
camData.clip_end = 5000.0;
const camOb = D.objects.new('HeroCam', camData);
scene.collection.objects.link(camOb);
camOb.location = [-360, 420, 260];
camOb.rotation_euler = Vector([0, 20, 8]).sub(camOb.location).to_track_quat('-Z', 'Y').to_euler();
scene.camera = camOb;

// Validate scene health before rendering.
const validation = await ba.scene.validate({});

// 8. Save milestone .blend first so it's always preserved.
await ba.session.save({ path: OUT_BLEND });

// 9. Define 4 showcase camera angles matching Pillar 19 spec.
const views = [
  { label: '1. Aerial Overview',      location: [-370,  430, 265], target: [  0,  10,   6], lens: 32, clip_end: 5000 },
  { label: '2. Harbour & Mosque',     location: [ -48,  268,  46], target: [  2,  84,  11], lens: 38, clip_end: 4000 },
  { label: '3. Harbour Close-Up',     location: [ -52,  196,  14], target: [  6, 118,   6], lens: 36, clip_end: 3000 },
  { label: '4. Street Canyon',        location: [ -35, -138,   8], target: [ -35,  84,  12], lens: 32, clip_end: 2000 }
];

// Fast workbench gate preview.
const wbSheet = await ba.render.contact_sheet({
  path: OUT_WORKBENCH,
  preset: 'workbench',
  tile_width: 640,
  tile_height: 360,
  cols: 2,
  views
});

// Final lit Cycles 4-angle contact sheet.
const litSheet = await ba.render.contact_sheet({
  path: OUT_SHEET,
  preset: 'scene',
  device: gpuEnabled ? 'GPU' : 'CPU',
  tile_width: 960,
  tile_height: 540,
  cols: 2,
  views
});

return {
  gpu_enabled: gpuEnabled,
  gpu_renderer: info && info.gpu ? info.gpu.renderer : null,
  device_used: litSheet.device || null,
  buildings: meta.BuildingCount ?? meta.buildingCount,
  instances_total: totalInstanced,
  archetypes_loaded: archCollections.size,
  validation_issues: validation && validation.issues ? validation.issues.length : 0,
  workbench_sheet: wbSheet.path,
  lit_sheet: litSheet.path,
  lit_cells: litSheet.cells,
  blend_path: OUT_BLEND
};
