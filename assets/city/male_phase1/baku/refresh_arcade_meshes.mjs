// refresh_arcade_meshes.mjs
// Replaces stale Arch_00..Arch_03 meshes in male_vfx.blend with the fixed non-coplanar
// 00..03_res_balcony_*.glb meshes (zero ground-floor Z-fighting), preserves instance tint
// material wiring, saves male_vfx.blend, and renders a verification close-up still.

const cfg = JSON.parse(fs.read('baku/params_vfx.json'));
const CACHE_DIR = cfg.root_dir + '\\cache';

await ba.session.open({ path: cfg.out_blend });
const info = await ba.session.info({});
if (!info || !info.gpu || !info.gpu.enabled) {
  throw new Error('GPU backend is not enabled in Baku session.');
}

function linkToOnly(ob, targetCol) {
  for (const c of Array.from(ob.users_collection)) {
    c.objects.unlink(ob);
  }
  targetCol.objects.link(ob);
}

function ensureInstanceTint(mat) {
  if (!mat || !mat.use_nodes) return;
  const nt = mat.node_tree;
  const bsdf = nt.nodes.get('Principled BSDF');
  if (!bsdf) return;
  const baseSock = bsdf.inputs.get('Base Color');
  if (!baseSock || nt.nodes.get('InstColorAttr')) return;

  const attr = nt.nodes.new('ShaderNodeAttribute');
  attr.name = 'InstColorAttr';
  attr.attribute_type = 'INSTANCER';
  attr.attribute_name = 'inst_color';

  const tc = nt.nodes.new('ShaderNodeTexCoord');
  const noise = nt.nodes.new('ShaderNodeTexNoise');
  noise.inputs.get('Scale').default_value = 0.55;
  noise.inputs.get('Detail').default_value = 5.0;
  noise.inputs.get('Roughness').default_value = 0.6;
  nt.links.new(tc.outputs.get('Object'), noise.inputs.get('Vector'));

  const mix = nt.nodes.new('ShaderNodeMix');
  mix.data_type = 'RGBA';
  mix.blend_type = 'MULTIPLY';
  mix.inputs.get('Factor').default_value = 0.16;
  nt.links.new(attr.outputs.get('Color'), mix.inputs.get('A'));
  nt.links.new(noise.outputs.get('Color'), mix.inputs.get('B'));
  nt.links.new(mix.outputs.get('Result'), baseSock);
}

// Find an existing wired facade_tint material to preserve identical pastel instance tinting.
let wiredFacadeTint = D.materials.get('facade_tint');
if (!wiredFacadeTint || !wiredFacadeTint.use_nodes || !wiredFacadeTint.node_tree.nodes.get('InstColorAttr')) {
  wiredFacadeTint = null;
  for (const m of Array.from(D.materials)) {
    if (m.name.includes('facade_tint') && m.use_nodes && m.node_tree.nodes.get('InstColorAttr')) {
      wiredFacadeTint = m;
      break;
    }
  }
}

const targets = [
  [0, '00_res_balcony_4f.glb'],
  [1, '01_res_balcony_5f.glb'],
  [2, '02_res_balcony_6f.glb'],
  [3, '03_res_balcony_7f.glb'],
];

const summary = [];
for (const [id, glbFile] of targets) {
  const colName = 'Arch_' + String(id).padStart(2, '0');
  const subCol = D.collections.get(colName);
  if (!subCol) throw new Error('Missing collection: ' + colName);

  // Remove old stale mesh objects from Arch_0X.
  const oldObjs = Array.from(subCol.objects);
  for (const o of oldObjs) {
    D.objects.remove(o, { do_unlink: true });
  }

  const before = new Set(Array.from(D.objects).map(o => o.name));
  const glbPath = CACHE_DIR + '\\' + glbFile;
  await ba.asset.import({ path: glbPath });
  C.view_layer.update();
  const added = Array.from(D.objects).filter(o => !before.has(o.name));
  const meshes = added.filter(o => o.type === 'MESH');

  let reboundSlots = 0;
  for (const m of meshes) {
    const mw = Matrix(m.matrix_world);
    m.parent = null;
    m.matrix_world = mw;
    linkToOnly(m, subCol);
    for (const slot of Array.from(m.material_slots)) {
      if (slot.material && slot.material.name.includes('facade_tint')) {
        if (wiredFacadeTint) {
          slot.material = wiredFacadeTint;
          reboundSlots++;
        } else {
          ensureInstanceTint(slot.material);
          wiredFacadeTint = slot.material;
          reboundSlots++;
        }
      }
    }
  }
  for (const o of added) {
    if (o.type !== 'MESH') D.objects.remove(o, { do_unlink: true });
  }
  summary.push({ colName, removed: oldObjs.length, imported_meshes: meshes.length, rebound_slots: reboundSlots });
}

await ba.session.save({ path: cfg.out_blend });

// Render quick EEVEE close-up verification still of waterfront arcade buildings.
const scene = C.scene;
scene.render.engine = 'BLENDER_EEVEE';
scene.render.resolution_x = 1920;
scene.render.resolution_y = 1080;
scene.render.resolution_percentage = 100;
scene.eevee.taa_render_samples = 12;
const cam = D.objects.get('HeroCam') || scene.camera;
scene.camera = cam;
cam.data.lens = 45;
cam.location = [70, 440, 14];
cam.rotation_euler = Vector([10, 385, 6]).sub(cam.location).to_track_quat('-Z', 'Y').to_euler();
C.view_layer.update();

const outPng = cfg.root_dir + '\\baku\\verify_arcade_fixed.png';
await ba.render.frame({ path: outPng, preset: 'scene', attach: 'none' });

return {
  updated: summary,
  wired_material: wiredFacadeTint ? wiredFacadeTint.name : null,
  verify_png: outPng,
};
