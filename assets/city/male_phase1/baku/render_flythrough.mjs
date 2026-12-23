// render_flythrough.mjs
// Pillar 19 Phase 3 — Animated 3-shot 1080p24 EEVEE Vulkan fly-through renderer for Malé, Maldives.
// Reads shot selection from baku/fly_shot.json ({ shot: "aerial" | "harbour_vfx" | "street_glide", frames: 48 }).

const cfg = JSON.parse(fs.read('baku/params_vfx.json'));
const fCfg = JSON.parse(fs.read('baku/fly_shot.json'));
const shot = fCfg.shot || 'aerial';
const totalFrames = fCfg.frames || 48;
const outDir = cfg.root_dir + '\\reel\\' + fCfg.out_subdir;

await ba.session.open({ path: cfg.out_blend });
const info = await ba.session.info({});
const gpuEnabled = Boolean(info && info.gpu && info.gpu.enabled);

const scene = C.scene;
scene.render.engine = 'BLENDER_EEVEE';
scene.render.resolution_x = 1920;
scene.render.resolution_y = 1080;
scene.render.resolution_percentage = 100;
scene.eevee.taa_render_samples = gpuEnabled ? 20 : 12;
try { scene.eevee.use_raytracing = true; } catch (_) {}
try { scene.eevee.volumetric_tile_size = '2'; } catch (_) {}
try { scene.eevee.use_volumetric_shadows = true; } catch (_) {}
try { scene.eevee.volumetric_end = 1500.0; } catch (_) {}

const cam = D.objects.get('HeroCam') || scene.camera;
scene.camera = cam;
cam.data.clip_start = 1.0;
cam.data.clip_end = 25000.0;

// References for animating shot 2 (harbour fire VDB + GPU splash + heat shimmer + flickering light).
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

// Pre-import VDB frames 6..18 for Shot 2 so we simply toggle visibility (zero unverified filepath change!).
const vdbFrames = new Map();
if (shot === 'harbour_vfx') {
  if (vdbOb) vdbOb.hide_render = true;
  for (let vf = 6; vf <= 18; vf++) {
    bpy.ops.object.volume_import({ filepath: cfg.fireball_dir + '\\frame_' + pad4(vf) + '.vdb', align: 'WORLD', location: [24.0, 472.0, 2.2] });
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

function lerp3(a, b, t) {
  return [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
}
function smooth(t) {
  return t * t * (3.0 - 2.0 * t);
}

let rendered = 0;

for (let i = 0; i < totalFrames; i++) {
  const u = smooth(i / Math.max(1, totalFrames - 1));
  let loc, tgt, lens;

  if (shot === 'aerial') {
    loc = lerp3([-760, 980, 410], [-145, 680, 108], u);
    tgt = lerp3([0, 180, 14], [10, 340, 12], u);
    lens = 32 + u * 4;
  } else if (shot === 'harbour_vfx') {
    loc = lerp3([102, 560, 24], [46, 518, 16], u);
    tgt = lerp3([20, 445, 11], [22, 462, 13], u);
    lens = 35;

    // Cycle solved GPU fluid caches (frames 6..18 looping smoothly).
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
    if (heatMapNode) {
      heatMapNode.inputs.get('Location').default_value = [0.0, 0.0, -i * 0.14];
    }
    if (fireLight && fireLight.data) {
      fireLight.data.energy = 115000.0 + Math.sin(i * 0.85) * 24000.0 + Math.cos(i * 1.9) * 14000.0;
    }
  } else {
    // street_glide — golden-hour waterfront glide past Republic Square palms & Golden Mosque dome.
    loc = lerp3([125, 424, 15], [-88, 434, 13], u);
    tgt = lerp3([-10, 345, 13], [-32, 345, 14], u);
    lens = 34;
  }

  cam.data.lens = lens;
  cam.location = loc;
  cam.rotation_euler = Vector(tgt).sub(cam.location).to_track_quat('-Z', 'Y').to_euler();
  C.view_layer.update();

  const outPng = outDir + '\\frame_' + pad4(i + 1) + '.png';
  await ba.render.frame({ path: outPng, preset: 'scene', attach: 'none' });
  rendered++;
}

return { shot, rendered, out_dir: outDir, gpu_enabled: gpuEnabled };
