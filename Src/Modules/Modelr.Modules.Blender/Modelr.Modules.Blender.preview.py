"""One picture of the models a job made, to judge them without opening them: four sides of one, or each of several.
blender -b --factory-startup -P this -- <out.png> <model> [<model> ...]"""
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

out, *files = sys.argv[sys.argv.index("--") + 1:]
CELL, MOST = 480, 36
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene


def load(path):
    """Everything in a file, in a collection of its own that isn't in the scene."""
    before = set(bpy.data.objects)
    kind = os.path.splitext(path)[1].lower()
    if kind == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path)
    elif kind in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    elif kind == ".obj":
        bpy.ops.wm.obj_import(filepath=path)
    else:
        with bpy.data.libraries.load(path) as (there, here):
            here.objects = there.objects
        for thing in here.objects:
            scene.collection.objects.link(thing)
    bpy.context.view_layer.update()
    things = [thing for thing in bpy.data.objects if thing not in before]
    corners = [thing.matrix_world @ Vector(corner) for thing in things if thing.type == "MESH" and not thing.hide_render for corner in thing.bound_box]
    kept = bpy.data.collections.new(os.path.basename(path))
    for thing in things:
        for home in list(thing.users_collection):
            home.objects.unlink(thing)
        if thing.type in ("MESH", "ARMATURE", "EMPTY", "CURVE"):
            kept.objects.link(thing)
        if thing.type == "MESH":
            show_painted_colors(thing.data)
    if not corners:
        raise ValueError("there is no model in it")
    low = Vector(min(c[i] for c in corners) for i in range(3))
    high = Vector(max(c[i] for c in corners) for i in range(3))
    return kept, (low + high) / 2, max((high - low).length, 1e-6)


def show_painted_colors(mesh):
    """Colors painted on the points only show if the material asks for them, and a game's own shader does that, not the file."""
    if not mesh.color_attributes or any(node.type == "TEX_IMAGE" for m in mesh.materials if m and m.node_tree for node in m.node_tree.nodes):
        return
    paint = bpy.data.materials.new("painted")
    paint.use_nodes = True
    color = paint.node_tree.nodes.new("ShaderNodeVertexColor")
    color.layer_name = mesh.color_attributes[max(mesh.color_attributes.render_color_index, 0)].name
    shader = next(node for node in paint.node_tree.nodes if node.type == "BSDF_PRINCIPLED")
    paint.node_tree.links.new(color.outputs["Color"], shader.inputs["Base Color"])
    shader.inputs["Roughness"].default_value = 0.8
    for slot in range(len(mesh.materials)):
        mesh.materials[slot] = paint
    if not len(mesh.materials):
        mesh.materials.append(paint)


loaded = []
for path in files[:MOST]:
    try:
        loaded.append((os.path.basename(path), *load(path)))
    except Exception as problem:  # an importer can fail in any way it likes; the others still show
        print("[modelr] No preview of", os.path.basename(path) + ":", problem)
if not loaded:
    sys.exit(3)

views = [(name, *rest, yaw) for (name, *rest) in loaded for yaw in ((0, 90, 180, 35) if len(loaded) == 1 else (35,))]
columns = math.ceil(math.sqrt(len(views)))
rows = math.ceil(len(views) / columns)
ink = bpy.data.materials.new("ink")
ink.use_nodes = True
ink.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.01, 0.01, 0.01, 1)
for at, (name, kept, middle, size, yaw) in enumerate(views):
    x, z = at % columns, -(at // columns)
    stand = bpy.data.objects.new(name, None)
    stand.instance_type, stand.instance_collection = "COLLECTION", kept
    # Turned instead of the camera, so every one is seen from the same height.
    stand.matrix_world = (Matrix.Translation((x, 0, z + 0.03)) @ Matrix.Rotation(math.radians(18), 4, "X") @ Matrix.Rotation(math.radians(yaw), 4, "Z")
                          @ Matrix.Scale(0.88 / size, 4) @ Matrix.Translation(-middle))
    scene.collection.objects.link(stand)
    if len(loaded) > 1:
        words = bpy.data.curves.new(name, "FONT")
        words.body, words.align_x = name, "CENTER"
        words.size = min(0.05, 1.6 / max(len(name), 1))
        words.materials.append(ink)
        label = bpy.data.objects.new(name + " label", words)
        label.location, label.rotation_euler = (x, -2, z - 0.48), (math.pi / 2, 0, 0)
        scene.collection.objects.link(label)

camera = bpy.data.objects.new("camera", bpy.data.cameras.new("camera"))
camera.data.type, camera.data.ortho_scale, camera.data.clip_end = "ORTHO", max(columns, rows), 100
camera.location, camera.rotation_euler = ((columns - 1) / 2, -20, -(rows - 1) / 2), (math.pi / 2, 0, 0)
scene.collection.objects.link(camera)
scene.camera = camera
for angles, strength in (((50, 0, -35), 3.0), ((70, 0, 60), 1.0)):
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy, sun.rotation_euler = strength, [math.radians(a) for a in angles]
    scene.collection.objects.link(sun)
scene.world = bpy.data.worlds.new("world")
scene.world.use_nodes = True
scene.world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.32, 0.34, 0.36, 1)
scene.render.engine = "BLENDER_EEVEE"
scene.view_settings.view_transform = "Standard"
cell = CELL if columns <= 4 else 320
scene.render.resolution_x, scene.render.resolution_y = columns * cell, rows * cell
scene.render.image_settings.file_format = "PNG"
scene.render.filepath = out
bpy.ops.render.render(write_still=True)
