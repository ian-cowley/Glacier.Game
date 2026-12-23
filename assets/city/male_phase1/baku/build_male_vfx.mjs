// build_male_vfx.mjs
// Pillar 19 Part B — Cinema Baku / Blender 5.3 + ba-fluid-gpu VFX Showcase for Malé, Maldives.
// Combines:
//   1. Solved OpenVDB combustion fireball (frame_0014.vdb) on a dark steel harbour fire barge at [18, 458, 0.2]
//   2. Solved GPU liquid + shallow_water splash & whitewater spray (frame 15) beside the barge
//   3. Physical Cycles refractive heat-convection shimmer column above the flame (IOR noise [1.000..1.024])
//   4. Late golden-hour tropical Nishita sky (14 deg elevation, AgX exposure -2.15) with warm fire reflections.

const cfg = JSON.parse(fs.read('baku/params_vfx.json'));

await ba.session.open({ path: cfg.base_blend });
const info = await ba.session.info({});
const gpuEnabled = Boolean(info && info.gpu && info.gpu.enabled);

const scene = C.scene;
scene.render.engine = 'BLENDER_EEVEE';
scene.eevee.taa_render_samples = gpuEnabled ? 64 : 24;
try { scene.eevee.use_raytracing = true; } catch (_) {}
try { scene.eevee.volumetric_tile_size = '2'; } catch (_) {}
try { scene.eevee.use_volumetric_shadows = true; } catch (_) {}
try { scene.eevee.volumetric_end = 1500.0; } catch (_) {}

// Dramatic late-golden-hour tropical sun for crisp orange fire & shimmering ocean reflections.
scene.view_settings.view_transform = 'AgX';
try { scene.view_settings.look = 'AgX - Medium High Contrast'; } catch (_) {}
scene.view_settings.exposure = -2.15;

if (scene.world && scene.world.use_nodes) {
  const wnt = scene.world.node_tree;
  for (const n of Array.from(wnt.nodes)) {
    if (n.type === 'TEX_SKY') {
      n.sun_elevation = 14.0 * Math.PI / 180.0;
      n.sun_rotation = 236.0 * Math.PI / 180.0;
      try { n.air_density = 1.65; n.dust_density = 1.45; n.ozone_density = 2.6; } catch (_) {}
    } else if (n.type === 'BACKGROUND') {
      n.inputs.get('Strength').default_value = 0.36;
    }
  }
}

// Slightly richer, glossier water reflections for golden sunset + firelight shimmer.
const oceanMat = D.materials.get('Maldives_Ocean_P1');
if (oceanMat && oceanMat.use_nodes) {
  const oBsdf = oceanMat.node_tree.nodes.get('Principled BSDF');
  if (oBsdf) {
    oBsdf.inputs.get('Roughness').default_value = 0.055;
    oBsdf.inputs.get('Specular IOR Level').default_value = 0.85;
  }
}

function getOrCreateCollection(name) {
  let col = D.collections.get(name);
  if (!col) {
    col = D.collections.new(name);
    scene.collection.children.link(col);
  }
  return col;
}
function linkToOnly(ob, col) {
  for (const c of Array.from(ob.users_collection)) c.objects.unlink(ob);
  col.objects.link(ob);
}

const vfxCol = getOrCreateCollection('HarbourVFX');

// 1. Dark weathered steel fire barge hull in clear open water in the north harbour basin (matches CityViewer (24, 0, -472)).
bpy.ops.mesh.primitive_cube_add({ size: 1.0, location: [24.0, 472.0, 0.85] });
const barge = C.active_object;
barge.name = 'FireBarge_Hull';
barge.scale = [14.0, 22.0, 2.3];
barge.rotation_euler = [0, 0, -0.25];
linkToOnly(barge, vfxCol);

const steelMat = D.materials.new('Weathered_Steel_Barge');
steelMat.use_nodes = true;
const snt = steelMat.node_tree;
const sBsdf = snt.nodes.get('Principled BSDF');
sBsdf.inputs.get('Base Color').default_value = [0.09, 0.10, 0.12, 1.0];
sBsdf.inputs.get('Metallic').default_value = 0.78;
sBsdf.inputs.get('Roughness').default_value = 0.48;
barge.data.materials.append(steelMat);

// Steel brazier containment rim on top of the barge deck.
bpy.ops.mesh.primitive_cylinder_add({ vertices: 24, radius: 5.2, depth: 0.9, location: [24.0, 472.0, 2.25] });
const rim = C.active_object;
rim.name = 'FireBarge_Rim';
linkToOnly(rim, vfxCol);
rim.data.materials.append(steelMat);

// Glowing ember bed disc inside the brazier.
bpy.ops.mesh.primitive_cylinder_add({ vertices: 24, radius: 4.5, depth: 0.25, location: [24.0, 472.0, 2.55] });
const emberBed = C.active_object;
emberBed.name = 'FireBarge_Embers';
linkToOnly(emberBed, vfxCol);
const emberMat = D.materials.new('Barge_Embers');
emberMat.use_nodes = true;
const eBsdf = emberMat.node_tree.nodes.get('Principled BSDF');
eBsdf.inputs.get('Base Color').default_value = [0.12, 0.03, 0.01, 1.0];
eBsdf.inputs.get('Emission Color').default_value = [1.0, 0.28, 0.04, 1.0];
eBsdf.inputs.get('Emission Strength').default_value = 28.0;
emberBed.data.materials.append(emberMat);

// 2. Solved OpenVDB combustion fireball (ba-fluid-gpu 18-frame sequence, frame 14).
bpy.ops.object.volume_import({ filepath: cfg.fireball_vdb, align: 'WORLD', location: [24.0, 472.0, 2.2] });
const vdbOb = C.active_object;
vdbOb.name = 'Harbour_Fireball_VDB';
vdbOb.scale = [8.2, 8.2, 10.2]; // dramatic roaring harbour fireball
linkToOnly(vdbOb, vfxCol);

let gridNames = [];
try {
  gridNames = Array.from(vdbOb.data.grids).map(g => g.name);
} catch (_) {}

const densityGrid = gridNames.includes('density') ? 'density' : (gridNames[0] || 'density');
const tempGrid = gridNames.includes('temperature') ? 'temperature' : (gridNames.includes('heat') ? 'heat' : (gridNames.includes('flame') ? 'flame' : densityGrid));

const fireMat = D.materials.new('Harbour_Fireball_Vol');
fireMat.use_nodes = true;
const fnt = fireMat.node_tree;
fnt.nodes.clear();
const fOut = fnt.nodes.new('ShaderNodeOutputMaterial');
const pVol = fnt.nodes.new('ShaderNodeVolumePrincipled');
pVol.inputs.get('Color').default_value = [0.16, 0.14, 0.13, 1.0];
pVol.inputs.get('Density').default_value = 0.0;
pVol.inputs.get('Blackbody Intensity').default_value = 0.0;
pVol.inputs.get('Anisotropy').default_value = 0.35;

const vInfo = fnt.nodes.new('ShaderNodeVolumeInfo');
const dMul = fnt.nodes.new('ShaderNodeMath');
dMul.operation = 'MULTIPLY';
dMul.inputs[1].default_value = 12.0;
fnt.links.new(vInfo.outputs.get('Density'), dMul.inputs[0]);
fnt.links.new(dMul.outputs.get('Value'), pVol.inputs.get('Density'));

// Drive rich orange-yellow-to-crimson flame purely from VolumeInfo Density + 3D turbulence so EEVEE never clips white or vanishes.
const fTc = fnt.nodes.new('ShaderNodeTexCoord');
const fNoise = fnt.nodes.new('ShaderNodeTexNoise');
fNoise.inputs.get('Scale').default_value = 2.2;
fNoise.inputs.get('Detail').default_value = 4.0;
fnt.links.new(fTc.outputs.get('Object'), fNoise.inputs.get('Vector'));

const nRemap = fnt.nodes.new('ShaderNodeMapRange');
nRemap.clamp = true;
nRemap.inputs.get('From Min').default_value = 0.25;
nRemap.inputs.get('From Max').default_value = 0.78;
nRemap.inputs.get('To Min').default_value = 0.45;
nRemap.inputs.get('To Max').default_value = 1.25;
fnt.links.new(fNoise.outputs.get('Fac'), nRemap.inputs.get('Value'));

const dMod = fnt.nodes.new('ShaderNodeMath');
dMod.operation = 'MULTIPLY';
fnt.links.new(vInfo.outputs.get('Density'), dMod.inputs[0]);
fnt.links.new(nRemap.outputs.get('Result'), dMod.inputs[1]);

const emNorm = fnt.nodes.new('ShaderNodeMapRange');
emNorm.clamp = true;
emNorm.inputs.get('From Min').default_value = 0.02;
emNorm.inputs.get('From Max').default_value = 0.28;
emNorm.inputs.get('To Min').default_value = 0.0;
emNorm.inputs.get('To Max').default_value = 1.0;
fnt.links.new(dMod.outputs.get('Value'), emNorm.inputs.get('Value'));

const emStr = fnt.nodes.new('ShaderNodeMapRange');
emStr.clamp = true;
emStr.inputs.get('From Min').default_value = 0.05;
emStr.inputs.get('From Max').default_value = 1.0;
emStr.inputs.get('To Min').default_value = 0.0;
emStr.inputs.get('To Max').default_value = 18.0;
fnt.links.new(emNorm.outputs.get('Result'), emStr.inputs.get('Value'));
fnt.links.new(emStr.outputs.get('Result'), pVol.inputs.get('Emission Strength'));

const emRamp = fnt.nodes.new('ShaderNodeValToRGB');
emRamp.color_ramp.elements[0].position = 0.0;
emRamp.color_ramp.elements[0].color = [0.18, 0.03, 0.005, 1.0];
emRamp.color_ramp.elements[1].position = 1.0;
emRamp.color_ramp.elements[1].color = [1.0, 0.88, 0.36, 1.0];
const m1 = emRamp.color_ramp.elements.new(0.32);
m1.color = [0.95, 0.16, 0.012, 1.0];
const m2 = emRamp.color_ramp.elements.new(0.68);
m2.color = [1.0, 0.48, 0.04, 1.0];
fnt.links.new(emNorm.outputs.get('Result'), emRamp.inputs.get('Fac'));
fnt.links.new(emRamp.outputs.get('Color'), pVol.inputs.get('Emission Color'));

fnt.links.new(pVol.outputs.get('Volume'), fOut.inputs.get('Volume'));
vdbOb.data.materials.append(fireMat);

// Warm firelight casting golden-orange reflections across the harbour water & dhonis.
const fireLightData = D.lights.new('Harbour_Fire_Light', 'POINT');
fireLightData.color = [1.0, 0.42, 0.10];
fireLightData.energy = 120000.0;
fireLightData.shadow_soft_size = 1.8;
const fireLightOb = D.objects.new('Harbour_Fire_Light', fireLightData);
vfxCol.objects.link(fireLightOb);
fireLightOb.location = [24.0, 472.0, 8.5];

// Fast surface-only tropical glossy water materials (no nested Beer-Lambert volume-scatter hangs).
function makeFastWaterMat(name, baseRgb, transmission) {
  const mat = D.materials.new(name);
  mat.use_nodes = true;
  const nt = mat.node_tree;
  const bsdf = nt.nodes.get('Principled BSDF');
  if (bsdf) {
    bsdf.inputs.get('Base Color').default_value = [baseRgb[0], baseRgb[1], baseRgb[2], 1.0];
    bsdf.inputs.get('Roughness').default_value = 0.04;
    bsdf.inputs.get('Specular IOR Level').default_value = 0.9;
    try { bsdf.inputs.get('Coat Weight').default_value = 1.0; } catch (_) {}
    try { bsdf.inputs.get('Transmission Weight').default_value = transmission; } catch (_) {}
    try { bsdf.inputs.get('IOR').default_value = 1.333; } catch (_) {}
  }
  return mat;
}
const fastShallowMat = makeFastWaterMat('Fast_Shallow_Splash', [0.06, 0.62, 0.70], 0.0);
const fastLiquidMat = makeFastWaterMat('Fast_Liquid_Splash', [0.42, 0.86, 0.90], 0.35);

// 3. Solved GPU water splash + shallow-water ripples beside the barge ([40.0, 478.0, 0.08]).
let splashLoaded = [];
try {
  const swOb = D.objects.new('Harbour_ShallowWater', D.meshes.new('Harbour_ShallowWater_Mesh'));
  vfxCol.objects.link(swOb);
  await ba.fluid.load_sequence_frame({
    object: swOb.name,
    sequence_dir: cfg.splash_dir,
    layer: 'shallow_water',
    frame: cfg.splash_frame
  });
  swOb.data.materials.clear();
  swOb.data.materials.append(fastShallowMat);
  swOb.location = [40.0, 478.0, 0.08];
  swOb.scale = [2.8, 2.8, 2.6];
  splashLoaded.push('shallow_water');
} catch (e) {
  splashLoaded.push('shallow_water_err:' + String(e));
}

try {
  const liqOb = D.objects.new('Harbour_Splash_Liquid', D.meshes.new('Harbour_Splash_Liquid_Mesh'));
  vfxCol.objects.link(liqOb);
  await ba.fluid.load_sequence_frame({
    object: liqOb.name,
    sequence_dir: cfg.splash_dir,
    layer: 'liquid',
    frame: cfg.splash_frame
  });
  liqOb.data.materials.clear();
  liqOb.data.materials.append(fastLiquidMat);
  liqOb.location = [40.0, 478.0, -0.35];
  liqOb.scale = [2.4, 2.4, 1.0];
  splashLoaded.push('liquid');
} catch (e) {
  splashLoaded.push('liquid_err:' + String(e));
}

// 4. Physical raytraced refractive heat-convection shimmer column rising above the fireball (open-ended, zero caps!).
bpy.ops.mesh.primitive_cone_add({ vertices: 36, radius1: 6.0, radius2: 10.5, depth: 26.0, end_fill_type: 'NOTHING', location: [24.0, 472.0, 29.0] });
const heatOb = C.active_object;
heatOb.name = 'Heat_Shimmer_Column';
heatOb.visible_shadow = false;
heatOb.visible_diffuse = false;
heatOb.visible_glossy = false;
heatOb.visible_transmission = false;
heatOb.visible_volume_scatter = false;
linkToOnly(heatOb, vfxCol);

const heatMat = D.materials.new('Air_Heat_Refraction');
heatMat.use_nodes = true;
try { heatMat.use_raytrace_refraction = true; } catch (_) {}
const hnt = heatMat.node_tree;
hnt.nodes.clear();
const hOut = hnt.nodes.new('ShaderNodeOutputMaterial');
const hBsdf = hnt.nodes.new('ShaderNodeBsdfPrincipled');
hBsdf.inputs.get('Base Color').default_value = [1.0, 1.0, 1.0, 1.0];
hBsdf.inputs.get('Roughness').default_value = 0.0;
hBsdf.inputs.get('Transmission Weight').default_value = 1.0;
try { hBsdf.inputs.get('Specular IOR Level').default_value = 0.0; } catch (_) {}
try { hBsdf.inputs.get('Coat Weight').default_value = 0.0; } catch (_) {}

// Modulate IOR subtly between 1.002 and 1.016 using rising stretched 3D noise for real mirage bending.
const hTc = hnt.nodes.new('ShaderNodeTexCoord');
const hMap = hnt.nodes.new('ShaderNodeMapping');
hMap.inputs.get('Scale').default_value = [0.65, 0.65, 0.22];
const hNoise = hnt.nodes.new('ShaderNodeTexNoise');
hNoise.inputs.get('Scale').default_value = 2.8;
hNoise.inputs.get('Detail').default_value = 4.0;
const hIor = hnt.nodes.new('ShaderNodeMapRange');
hIor.clamp = true;
hIor.inputs.get('From Min').default_value = 0.25;
hIor.inputs.get('From Max').default_value = 0.78;
hIor.inputs.get('To Min').default_value = 1.002;
hIor.inputs.get('To Max').default_value = 1.016;

// Fade refraction seamlessly into Transparent BSDF near silhouette edges so borders vanish completely.
const lw = hnt.nodes.new('ShaderNodeLayerWeight');
lw.inputs.get('Blend').default_value = 0.50;
const edgeFade = hnt.nodes.new('ShaderNodeMapRange');
edgeFade.clamp = true;
edgeFade.inputs.get('From Min').default_value = 0.0;
edgeFade.inputs.get('From Max').default_value = 0.30;
edgeFade.inputs.get('To Min').default_value = 0.0;
edgeFade.inputs.get('To Max').default_value = 1.0;

const hTransp = hnt.nodes.new('ShaderNodeBsdfTransparent');
const hMix = hnt.nodes.new('ShaderNodeMixShader');

hnt.links.new(hTc.outputs.get('Object'), hMap.inputs.get('Vector'));
hnt.links.new(hMap.outputs.get('Vector'), hNoise.inputs.get('Vector'));
hnt.links.new(hNoise.outputs.get('Fac'), hIor.inputs.get('Value'));
hnt.links.new(hIor.outputs.get('Result'), hBsdf.inputs.get('IOR'));
hnt.links.new(lw.outputs.get('Facing'), edgeFade.inputs.get('Value'));
hnt.links.new(edgeFade.outputs.get('Result'), hMix.inputs.get('Fac'));
hnt.links.new(hBsdf.outputs.get('BSDF'), hMix.inputs[1]);
hnt.links.new(hTransp.outputs.get('BSDF'), hMix.inputs[2]);
hnt.links.new(hMix.outputs.get('Shader'), hOut.inputs.get('Surface'));
heatOb.data.materials.append(heatMat);

// Aim hero camera framing barge fire, heat column, water splash, Golden Mosque & skyline.
const heroCam = D.objects.get('HeroCam') || C.scene.camera;
if (heroCam) {
  heroCam.data.lens = 36;
  heroCam.location = [76.0, 536.0, 20.0];
  heroCam.rotation_euler = Vector([18.0, 430.0, 12.0]).sub(heroCam.location).to_track_quat('-Z', 'Y').to_euler();
  scene.camera = heroCam;
}

C.view_layer.update();
await ba.session.save({ path: cfg.out_blend });

const views = [
  { label: '1. Harbour Fire & Skyline',     location: [ 78, 548, 24], target: [ 18, 430, 12], lens: 34, clip_end: 20000 },
  { label: '2. Macro Flame & Heat Shimmer', location: [ 42, 506, 16], target: [ 24, 472, 17], lens: 42, clip_end: 10000 },
  { label: '3. GPU Water Splash & Ripples', location: [ 56, 494,  7], target: [ 40, 478,  2.2], lens: 40, clip_end: 10000 },
  { label: '4. Dusk Waterfront Reflections',location: [-38, 534, 12], target: [ 26, 470, 11], lens: 36, clip_end: 20000 }
];

const sheet = await ba.render.contact_sheet({
  path: cfg.out_sheet,
  preset: 'scene',
  device: gpuEnabled ? 'GPU' : 'CPU',
  tile_width: 960,
  tile_height: 540,
  cols: 2,
  views
});

const hero = await ba.render.frame({
  path: cfg.out_hero,
  preset: 'scene',
  device: gpuEnabled ? 'GPU' : 'CPU'
});

return {
  gpu_enabled: gpuEnabled,
  vdb_grids: gridNames,
  density_grid: densityGrid,
  temp_grid: tempGrid,
  splash_loaded: splashLoaded,
  sheet_path: sheet.path,
  sheet_cells: sheet.cells,
  hero_path: hero.path,
  hero_luma: hero.stats ? hero.stats.mean_luma : null,
  blend_path: cfg.out_blend
};
