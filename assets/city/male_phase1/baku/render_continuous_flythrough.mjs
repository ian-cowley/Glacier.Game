// render_continuous_flythrough.mjs
// Pillar 19 — Continuous zero-repeat EEVEE Vulkan fly-through renderer for Malé, Maldives.
// Reads baku/fly_shot.json ({ part: "hook" | "vfx", frames: 576 | 504, out_subdir: "hook_24s" | "vfx_21s" }).

const cfg = JSON.parse(fs.read('baku/params_vfx.json'));
const fCfg = JSON.parse(fs.read('baku/fly_shot.json'));
const part = fCfg.part || 'hook';
const totalFrames = fCfg.frames || (part === 'hook' ? 576 : 504);
const outDir = cfg.root_dir + '\\reel\\' + (fCfg.out_subdir || (part === 'hook' ? 'hook_24s' : 'vfx_21s'));

await ba.session.open({ path: cfg.out_blend });
const info = await ba.session.info({});
const gpuEnabled = Boolean(info && info.gpu && info.gpu.enabled);
if (!gpuEnabled) {
  throw new Error('GPU backend is not enabled in Baku session — refusing software render.');
}

const scene = C.scene;
scene.render.engine = 'BLENDER_EEVEE';
scene.render.resolution_x = 1920;
scene.render.resolution_y = 1080;
scene.render.resolution_percentage = 100;
scene.eevee.taa_render_samples = part === 'hook' ? 10 : 12;
try { scene.eevee.use_raytracing = true; } catch (_) {}
try { scene.eevee.volumetric_tile_size = part === 'hook' ? '4' : '2'; } catch (_) {}
try { scene.eevee.use_volumetric_shadows = true; } catch (_) {}
try { scene.eevee.volumetric_end = 1500.0; } catch (_) {}

const cam = D.objects.get('HeroCam') || scene.camera;
scene.camera = cam;
cam.data.clip_start = 1.0;
cam.data.clip_end = 25000.0;

const vdbOb = D.objects.get('Harbour_Fireball_VDB');
const swOb = D.objects.get('Harbour_ShallowWater');
const liqOb = D.objects.get('Harbour_Splash_Liquid');
const fastShallowMat = D.materials.get('Fast_Shallow_Splash');
const fastLiquidMat = D.materials.get('Fast_Liquid_Splash');
const heatMat = D.materials.get('Air_Heat_Refraction');
const fireMat = D.materials.get('Harbour_Fireball_Vol');
const fireLight = D.objects.get('Harbour_Fire_Light');
const vfxCol = D.collections.get('HarbourVFX') || scene.collection;

let heatMapNode = null;
if (heatMat && heatMat.use_nodes) {
  for (const n of Array.from(heatMat.node_tree.nodes)) {
    if (n.type === 'MAPPING') { heatMapNode = n; break; }
  }
}

const pad4 = n => String(n).padStart(4, '0');

// Pre-import OpenVDB fireball frames 6..18 for part "vfx" so we toggle hide_render cleanly per frame.
const vdbFrames = new Map();
if (part === 'vfx') {
  if (vdbOb) vdbOb.hide_render = true;
  for (let vf = 6; vf <= 18; vf++) {
    bpy.ops.object.volume_import({
      filepath: cfg.fireball_dir + '\\frame_' + pad4(vf) + '.vdb',
      align: 'WORLD',
      location: [24.0, 472.0, 2.2]
    });
    const ob = C.active_object;
    ob.name = 'Fireball_VDB_' + pad4(vf);
    ob.scale = [8.2, 8.2, 10.2];
    ob.hide_render = true;
    for (const c of Array.from(ob.users_collection)) c.objects.unlink(ob);
    vfxCol.objects.link(ob);
    if (fireMat) ob.data.materials.append(fireMat);
    vdbFrames.set(vf, ob);
  }
}

function smooth(t) {
  return t * t * (3.0 - 2.0 * t);
}

function catmullRom3(pts, u) {
  const segs = pts.length - 1;
  const s = Math.max(0, Math.min(1, u)) * segs;
  const i = Math.min(Math.floor(s), segs - 1);
  const t = s - i;
  const t2 = t * t;
  const t3 = t2 * t;
  const p0 = pts[Math.max(0, i - 1)];
  const p1 = pts[i];
  const p2 = pts[i + 1];
  const p3 = pts[Math.min(pts.length - 1, i + 2)];
  return [
    0.5 * ((2 * p1[0]) + (-p0[0] + p2[0]) * t + (2 * p0[0] - 5 * p1[0] + 4 * p2[0] - p3[0]) * t2 + (-p0[0] + 3 * p1[0] - 3 * p2[0] + p3[0]) * t3),
    0.5 * ((2 * p1[1]) + (-p0[1] + p2[1]) * t + (2 * p0[1] - 5 * p1[1] + 4 * p2[1] - p3[1]) * t2 + (-p0[1] + 3 * p1[1] - 3 * p2[1] + p3[1]) * t3),
    0.5 * ((2 * p1[2]) + (-p0[2] + p2[2]) * t + (2 * p0[2] - 5 * p1[2] + 4 * p2[2] - p3[2]) * t2 + (-p0[2] + 3 * p1[2] - 3 * p2[2] + p3[2]) * t3),
  ];
}

const hookLoc = [
  [-780, 1020, 420],
  [-480, 740, 210],
  [-180, 560, 115],
  [125, 595, 42],
];
const hookTgt = [
  [0, 180, 14],
  [10, 320, 14],
  [20, 420, 14],
  [22, 462, 13],
];

const vfxLoc = [
  [125, 595, 42],
  [76, 535, 21],
  [38, 505, 16],
  [10, 438, 14],
  [-115, 428, 16],
];
const vfxTgt = [
  [22, 462, 13],
  [24, 472, 12],
  [20, 465, 13],
  [-12, 345, 14],
  [-28, 345, 15],
];

let rendered = 0;

for (let i = 0; i < totalFrames; i++) {
  const u = smooth(i / Math.max(1, totalFrames - 1));
  let loc, tgt, lens;

  if (part === 'hook') {
    loc = catmullRom3(hookLoc, u);
    tgt = catmullRom3(hookTgt, u);
    lens = 30.0 + u * 5.0;
  } else {
    loc = catmullRom3(vfxLoc, u);
    tgt = catmullRom3(vfxTgt, u);
    lens = 35.0 - u * 1.0;

    const fluidFrame = 6 + (i % 13);
    for (const [kf, ob] of vdbFrames.entries()) {
      ob.hide_render = (kf !== fluidFrame);
    }
    if (swOb) {
      try {
        await ba.fluid.load_sequence_frame({ object: swOb.name, sequence_dir: cfg.splash_dir, layer: 'shallow_water', frame: fluidFrame });
        if (fastShallowMat) { swOb.data.materials.clear(); swOb.data.materials.append(fastShallowMat); }
      } catch (_) {}
    }
    if (liqOb) {
      try {
        await ba.fluid.load_sequence_frame({ object: liqOb.name, sequence_dir: cfg.splash_dir, layer: 'liquid', frame: fluidFrame });
        if (fastLiquidMat) { liqOb.data.materials.clear(); liqOb.data.materials.append(fastLiquidMat); }
      } catch (_) {}
    }
  }

  if (heatMapNode) {
    heatMapNode.inputs.get('Location').default_value = [0.0, 0.0, -i * 0.14];
  }
  if (fireLight && fireLight.data) {
    fireLight.data.energy = 115000.0 + Math.sin(i * 0.85) * 24000.0 + Math.cos(i * 1.9) * 14000.0;
  }

  cam.data.lens = lens;
  cam.location = loc;
  cam.rotation_euler = Vector(tgt).sub(cam.location).to_track_quat('-Z', 'Y').to_euler();
  C.view_layer.update();

  const outPng = outDir + '\\frame_' + pad4(i + 1) + '.png';
  await ba.render.frame({ path: outPng, preset: 'scene', attach: 'none' });
  rendered++;
}

return { part, rendered, out_dir: outDir, gpu_enabled: gpuEnabled };
