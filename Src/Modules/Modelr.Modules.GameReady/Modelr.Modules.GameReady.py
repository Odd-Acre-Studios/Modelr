"""Turn a heavy generated model into a light one for a game. Run by the Game-ready module, inside Blender.

Arguments after "--":  input  output  triangles  texture-size  height (0 = leave the size alone)
The input is a .glb or .fbx file, and the output is saved the same way.

1. Copies the model and cuts the copy down to the triangle count.
2. Gives the copy a new texture layout.
3. Bakes the original's color, metal/roughness and surface detail onto the copy.
4. Turns it to face forward, puts its feet at the origin and saves it.
"""
import heapq
import math
import os
import sys

import bpy
import bmesh  # only exists once bpy is loaded
import numpy as np
from mathutils import Matrix

src, dst, tris, size, height = sys.argv[sys.argv.index("--") + 1:][:5]
tris, size, height = int(tris), int(size), float(height)
fbx = os.path.splitext(src)[1].lower() == ".fbx"


def say(text):
    print("[game-ready] " + text, flush=True)


def only(*objs):
    """Select just these, the last one active."""
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[-1]


def count(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


bpy.ops.wm.read_factory_settings(use_empty=True)
if fbx:
    bpy.ops.import_scene.fbx(filepath=src)
else:
    bpy.ops.import_scene.gltf(filepath=src)
meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
if not meshes:
    sys.exit("there's no model in that file")
only(*meshes)
if len(meshes) > 1:
    bpy.ops.object.join()
high = bpy.context.view_layer.objects.active
bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
extent = max(high.dimensions)
say("original: %d triangles" % count(high))

# --- 1. lighter copy -------------------------------------------------------
low = high.copy()
low.data = high.data.copy()
bpy.context.scene.collection.objects.link(low)
only(low)
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.mesh.remove_doubles(threshold=extent * 1e-5)   # join the cuts left by the old texture layout
bpy.ops.mesh.delete_loose()
bpy.ops.mesh.quads_convert_to_tris()
bpy.ops.object.mode_set(mode="OBJECT")


def tidy(me):
    """Drop crumbs and hidden inner shells, which cost triangles and are never seen."""
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    seen, parts = set(), []
    for f in bm.faces:
        if f.index in seen:
            continue
        seen.add(f.index)
        part, todo = [], [f]
        while todo:
            g = todo.pop()
            part.append(g)
            for e in g.edges:
                for h in e.link_faces:
                    if h.index not in seen:
                        seen.add(h.index)
                        todo.append(h)
        vol = sum(g.verts[0].co.dot(g.verts[i].co.cross(g.verts[i + 1].co)) / 6
                  for g in part for i in range(1, len(g.verts) - 1))
        parts.append((vol, part))
    if not parts:
        sys.exit("the surface couldn't be rebuilt")
    biggest = max(v for v, _ in parts)
    gone = [f for v, part in parts if v < biggest * 2e-6 for f in part]   # inner shells have negative volume
    bmesh.ops.delete(bm, geom=gone, context="FACES")
    bm.to_mesh(me)
    bm.free()
    return len(parts)


# Generated surfaces are riddled with tiny hidden tunnels that stop a model getting light.
# Rebuilding the surface clears them. The detail this softens comes back in the bake.
voxel = extent / 420


def grow(a, steps=1, inside=None):
    """Spread a 3D mask to its six neighbors."""
    for _ in range(steps):
        b = a.copy()
        for ax in range(3):
            lo = [slice(None)] * 3
            hi = [slice(None)] * 3
            lo[ax], hi[ax] = slice(None, -1), slice(1, None)
            b[tuple(hi)] |= a[tuple(lo)]
            b[tuple(lo)] |= a[tuple(hi)]
        a = b if inside is None else b & inside
    return a


def filling(me):
    """A blocky mesh of the hollow inside a model, or None if it is solid.

    Generated models are thin shells with an inner wall just behind the outer one. Left hollow,
    the inner wall pokes through when the model is simplified and shows as black specks.
    """
    cell = extent / 200
    v = np.empty(len(me.vertices) * 3, dtype=np.float32)
    me.vertices.foreach_get("co", v)
    v = v.reshape(-1, 3)
    origin = v.min(0) - 6 * cell
    idx = ((v - origin) / cell).astype(np.int32)
    wall = np.zeros(idx.max(0) + 7, dtype=bool)
    wall[tuple(idx.T)] = True
    # flood the outside, with the walls thickened so it can't seep in through small holes
    free = ~grow(wall, 2)
    out = np.zeros_like(wall)
    out[0] = True
    out &= free
    while True:
        before = int(out.sum())
        for ax in range(3):         # sweep each way along each axis, far quicker than one cell at a time
            for step in (1, -1):
                o = np.moveaxis(out, ax, 0)[::step]
                f = np.moveaxis(free, ax, 0)[::step]
                for k in range(1, len(o)):
                    o[k] |= o[k - 1] & f[k]
        if int(out.sum()) == before:
            break
    out = grow(out, 5, inside=~wall)    # take back the thickening, and reach into real gaps
    fill = ~grow(out | (wall & grow(out)), 1) & ~out
    if fill.sum() < 50:
        return None
    # one square for each side of a filled cell that faces an empty one
    pad = np.pad(fill, 1)
    corners, faces = [], []
    for ax in range(3):
        for side in (1, -1):
            c = np.argwhere(pad & ~np.roll(pad, -side, ax)) - 1
            u, w = (ax + 1) % 3, (ax + 2) % 3
            quad = np.zeros((4, 3), dtype=np.int32)
            quad[:, ax] = side > 0
            quad[[1, 2], u] = 1
            quad[[2, 3], w] = 1
            if side < 0:
                quad = quad[::-1]
            corners.append((c[:, None] + quad).reshape(-1, 3))
    corners = np.concatenate(corners)
    uniq, inv = np.unique(corners, axis=0, return_inverse=True)
    made = bpy.data.meshes.new("filling")
    made.from_pydata((uniq * cell + origin).tolist(), [], inv.reshape(-1, 4).tolist())
    say("filled the hollow inside (%.0f%% of its volume)" % (100 * fill.sum() / max(1, (~out).sum())))
    return made


def rebuild(voxel, seal, plug=None):
    """Remake the surface from a 3D grid. Swelling it and shrinking it back seals pits narrower than 2 x seal."""
    ng = bpy.data.node_groups.new("rebuild", "GeometryNodeTree")
    ng.interface.new_socket("Geometry", in_out="INPUT", socket_type="NodeSocketGeometry")
    ng.interface.new_socket("Geometry", in_out="OUTPUT", socket_type="NodeSocketGeometry")
    add, link = ng.nodes.new, ng.links.new

    def to_grid(mesh_socket):
        g = add("GeometryNodeMeshToSDFGrid")
        g.inputs["Voxel Size"].default_value = voxel
        g.inputs["Band Width"].default_value = math.ceil(seal / voxel) + 3
        link(mesh_socket, g.inputs["Mesh"])
        return g.outputs[0]

    half = voxel / 2        # left on at the end: thin cloth gets a hair thicker, so its two sides stay apart
    grid = to_grid(add("NodeGroupInput").outputs[0])
    if plug:
        obj = bpy.data.objects.new("filling", plug)
        bpy.context.scene.collection.objects.link(obj)
        info = add("GeometryNodeObjectInfo")
        info.inputs["Object"].default_value = obj
        both = add("GeometryNodeSDFGridBoolean")
        both.operation = "UNION"
        sockets = [i for i in both.inputs if i.enabled]
        link(grid, sockets[0])
        link(to_grid(info.outputs["Geometry"]), sockets[-1])
        grid = both.outputs[0]
    for distance in (seal, half - seal) if seal else ():
        o = add("GeometryNodeSDFGridOffset")
        o.inputs["Distance"].default_value = distance
        link(grid, o.inputs[0])
        grid = o.outputs[0]
    mesh = add("GeometryNodeGridToMesh")
    mesh.inputs["Threshold"].default_value = 0.0      # the surface is where the distance is zero
    link(grid, mesh.inputs[0])
    link(mesh.outputs[0], add("NodeGroupOutput").inputs[0])
    m = low.modifiers.new("rebuild", "NODES")
    m.node_group = ng
    bpy.ops.object.modifier_apply(modifier=m.name)
    if plug:
        bpy.data.objects.remove(obj, do_unlink=True)


rebuild(voxel, 0)                                    # an even surface, to find the hollow
rebuild(voxel, voxel * 2, filling(low.data))
n = tidy(low.data)
say("rebuilt the surface: %d triangles, %d separate parts" % (count(low), n))
for _ in range(3):      # it can stop a little short, so go again
    now = count(low)
    if now <= tris * 1.02:
        break
    m = low.modifiers.new("light", "DECIMATE")
    m.ratio = tris / now
    m.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier=m.name)


def iron(me, rounds=15):
    """Simplifying can fold a triangle back on itself, which shows as a dark speck. Relax those spots flat."""
    bm = bmesh.new()
    bm.from_mesh(me)
    for _ in range(rounds):
        bm.normal_update()
        folded = {v for f in bm.faces if min(f.normal.dot(v.normal) for v in f.verts) < 0.1 for v in f.verts}
        if not folded:
            break
        bmesh.ops.smooth_vert(bm, verts=list(folded), factor=0.5, use_axis_x=True, use_axis_y=True, use_axis_z=True)
    bm.to_mesh(me)
    bm.free()


iron(low.data)
say("light version: %d triangles" % count(low))

# --- 2. new texture layout ---------------------------------------------------
while low.data.uv_layers:
    low.data.uv_layers.remove(low.data.uv_layers[0])
low.data.uv_layers.new(name="UVMap")
if low.data.has_custom_normals:
    bpy.ops.mesh.customdata_custom_splitnormals_clear()
bpy.ops.object.shade_smooth()
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.object.mode_set(mode="OBJECT")


def smooth_regions(me, rounds=12, smallest=24):
    """Group triangles into a few large patches that each face roughly one way.

    Cutting the texture along these, not at every sharp fold, keeps it from shattering into scraps.
    """
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    n = len(bm.faces)
    area = np.array([f.calc_area() for f in bm.faces])
    nor = np.array([f.normal[:] for f in bm.faces])
    pairs = np.array([[e.link_faces[0].index, e.link_faces[1].index] for e in bm.edges if len(e.link_faces) == 2])
    a, b = np.concatenate([pairs[:, 0], pairs[:, 1]]), np.concatenate([pairs[:, 1], pairs[:, 0]])
    # blur the facing direction across neighbors, so fur and folds don't count as corners
    blur = nor * area[:, None]
    for _ in range(rounds):
        add = np.zeros_like(blur)
        np.add.at(add, a, blur[b])
        blur = blur + add
        blur /= np.linalg.norm(blur, axis=1, keepdims=True) + 1e-12
        blur *= (area / area.mean()).clip(0.2, 5)[:, None]
    blur /= np.linalg.norm(blur, axis=1, keepdims=True) + 1e-12
    near = [[] for _ in range(n)]
    for i, j in pairs:
        near[i].append(j)
        near[j].append(i)
    # grow each patch while triangles still face within about 55 degrees of it
    label = np.full(n, -1)
    sizes = []
    for seed in np.argsort(-area):
        if label[seed] >= 0:
            continue
        me_id, heap, mean = len(sizes), [(0.0, int(seed))], blur[seed].copy()
        got = 0
        while heap:
            _, f = heapq.heappop(heap)
            if label[f] >= 0:
                continue
            d = blur[f] @ mean / (np.linalg.norm(mean) + 1e-12)
            if d < 0.57 or nor[f] @ mean / (np.linalg.norm(mean) + 1e-12) < 0.05:
                continue
            label[f] = me_id
            got += 1
            mean += blur[f] * area[f] / area[seed]
            for g in near[f]:
                if label[g] < 0:
                    heapq.heappush(heap, (1 - float(blur[g] @ mean) / (np.linalg.norm(mean) + 1e-12), g))
        if not got:
            label[seed] = me_id
            got = 1
        sizes.append(got)
    # hand scraps to whichever neighboring patch they share most edges with
    for _ in range(6):
        counts = np.bincount(label, minlength=len(sizes))
        moved = 0
        for f in np.flatnonzero(counts[label] < smallest):
            others = [label[g] for g in near[f] if counts[label[g]] > counts[label[f]] and nor[f] @ nor[g] > -0.2]
            if others:
                label[f] = max(set(others), key=others.count)
                moved += 1
        if not moved:
            break
    for e in bm.edges:
        e.seam = bool(len(e.link_faces) != 2 or label[e.link_faces[0].index] != label[e.link_faces[1].index])
    bm.to_mesh(me)
    bm.free()
    return len(np.unique(label))


say("texture layout: %d patches" % smooth_regions(low.data))


def recut(me):
    """Fix a texture layout by adding cuts. Returns how many problems were found.

    Squashed or flipped triangles are cut out. A patch that lies over itself would have two places on the
    model sharing the same bit of texture, so it is cut in half across its longest side.
    """
    bm = bmesh.new()
    bm.from_mesh(me)
    uv = bm.loops.layers.uv.active
    bm.faces.ensure_lookup_table()
    tri = np.array([[tuple(l[uv].uv) for l in f.loops[:3]] for f in bm.faces])
    where = np.array([tuple(f.calc_center_median()) for f in bm.faces])
    real = np.array([f.calc_area() for f in bm.faces])
    side = tri[:, 1:] - tri[:, :1]
    area = (side[:, 0, 0] * side[:, 1, 1] - side[:, 0, 1] * side[:, 1, 0]) / 2
    flat = area / np.maximum(real, 1e-12)
    bad = flat < 0.12 * np.median(flat)
    problems = int(bad.sum())

    patch = np.full(len(tri), -1)
    patches = []
    for f in bm.faces:
        if patch[f.index] >= 0:
            continue
        patch[f.index] = len(patches)
        group = [f]
        for g in group:                 # grows while it is walked
            for e in g.edges:
                if not e.seam:
                    for h in e.link_faces:
                        if patch[h.index] < 0:
                            patch[h.index] = len(patches)
                            group.append(h)
        patches.append([g.index for g in group])

    piece = np.zeros(len(tri), dtype=np.int64)
    piece[bad] = 1
    pixel = math.sqrt(np.abs(area).sum() / 0.55) / size     # about one texture pixel, once packed
    for members in patches:
        members = np.array([k for k in members if not bad[k]])
        if len(members) < 2:
            continue
        t = tri[members]
        t = (t - t.min((0, 1))) / pixel
        shape = np.ceil(t.max((0, 1))).astype(int) + 2
        used = np.zeros(shape, dtype=np.int16)
        for a, b, c in t:
            lo = np.floor(np.minimum(np.minimum(a, b), c)).astype(int)
            hi = np.ceil(np.maximum(np.maximum(a, b), c)).astype(int) + 1
            x = np.arange(lo[0], hi[0])[:, None] + 0.5
            y = np.arange(lo[1], hi[1])[None] + 0.5
            inside = True
            for p, q in ((a, b), (b, c), (c, a)):
                inside = inside & ((q[0] - p[0]) * (y - p[1]) - (q[1] - p[1]) * (x - p[0]) > 1e-6)
            used[lo[0]:hi[0], lo[1]:hi[1]] += inside
        if (used > 1).sum() > 3:
            w = where[members]
            axis = np.ptp(w, axis=0).argmax()
            piece[members[w[:, axis] > np.median(w[:, axis])]] = 2
            problems += 1
    for e in bm.edges:
        if len(e.link_faces) == 2 and piece[e.link_faces[0].index] != piece[e.link_faces[1].index]:
            e.seam = True
    bm.to_mesh(me)
    bm.free()
    return problems


for attempt in range(9):
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.unwrap(method="ANGLE_BASED", margin=0.0)
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.average_islands_scale()
    bpy.ops.object.mode_set(mode="OBJECT")
    problems = recut(low.data) if attempt < 8 else 0
    if not problems:
        break
    say("  fixing the layout: %d problem%s" % (problems, "" if problems == 1 else "s"))
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.select_all(action="SELECT")
bpy.ops.uv.pack_islands(rotate=True, margin_method="FRACTION", margin=4.0 / size)
bpy.ops.object.mode_set(mode="OBJECT")

# --- 3. bake ---------------------------------------------------------------
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.samples = 1
scene.cycles.use_denoising = False
scene.cycles.device = "CPU"
say("baking the colors and detail")


def principled(mat):
    return next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")


def show_as_light(mats, socket_name):
    """Make each material glow with one of its inputs, so a bake records that input exactly."""
    for mat in mats:
        nt = mat.node_tree
        out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL" and n.is_active_output)
        em = nt.nodes.get("bake") or nt.nodes.new("ShaderNodeEmission")
        em.name = "bake"
        for link in list(em.inputs["Color"].links):
            nt.links.remove(link)
        s = principled(mat).inputs[socket_name]
        if s.is_linked:
            nt.links.new(s.links[0].from_socket, em.inputs["Color"])
        elif hasattr(s.default_value, "__len__"):
            em.inputs["Color"].default_value = tuple(s.default_value)
        else:
            em.inputs["Color"].default_value = (s.default_value,) * 3 + (1.0,)
        nt.links.new(em.outputs["Emission"], out.inputs["Surface"])


def show_normally(mats):
    for mat in mats:
        nt = mat.node_tree
        out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL" and n.is_active_output)
        nt.links.new(principled(mat).outputs["BSDF"], out.inputs["Surface"])


mat = bpy.data.materials.new("Material")
mat.use_nodes = True
low.data.materials.clear()
low.data.materials.append(mat)
nodes, links = mat.node_tree.nodes, mat.node_tree.links
high_mats = [m for m in high.data.materials if m]


def bake(name, kind, color):
    img = bpy.data.images.new(name, size, size, alpha=False)
    img.colorspace_settings.name = "sRGB" if color else "Non-Color"
    node = nodes.new("ShaderNodeTexImage")
    node.image = img
    nodes.active = node
    only(high, low)
    bpy.ops.object.bake(type=kind, use_selected_to_active=True, cage_extrusion=extent * 0.012,
                        max_ray_distance=extent * 0.035, margin=max(4, size // 128), use_clear=True)
    say("baked " + name)
    return node


show_as_light(high_mats, "Base Color")
color = bake("BaseColor", "EMIT", True)
show_as_light(high_mats, "Metallic")
metal = bake("Metallic", "EMIT", False)
show_as_light(high_mats, "Roughness")
rough = bake("Roughness", "EMIT", False)
show_normally(high_mats)
normal = bake("Normal", "NORMAL", False)
# Where the original folds in on itself, the baked direction points into the model and shows as a black speck.
px = np.empty(size * size * 4, dtype=np.float32)
normal.image.pixels.foreach_get(px)
px = px.reshape(-1, 4)
v = px[:, :3] * 2 - 1
bad = v[:, 2] < 0.25
v[bad, :2] *= 0.0
v[bad, 2] = 1.0
px[:, :3] = v * 0.5 + 0.5
normal.image.pixels.foreach_set(px.ravel())
normal.image.update()
say("corrected %.1f%% of the detail texture" % (100 * bad.mean()))

bsdf = principled(mat)
links.new(color.outputs["Color"], bsdf.inputs["Base Color"])
links.new(metal.outputs["Color"], bsdf.inputs["Metallic"])
links.new(rough.outputs["Color"], bsdf.inputs["Roughness"])
nmap = nodes.new("ShaderNodeNormalMap")
links.new(normal.outputs["Color"], nmap.inputs["Color"])
links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])

# --- 4. face forward, feet on the ground -------------------------------------
bpy.data.objects.remove(high, do_unlink=True)
only(low)
if not fbx:
    low.data.transform(Matrix.Rotation(math.pi, 4, "Z"))   # the generator makes everything face backwards; an FBX is from elsewhere
if height > 0:
    low.data.transform(Matrix.Scale(height / max(low.dimensions.z, 1e-9), 4))
low.data.update()
xs, ys, zs = zip(*(v.co for v in low.data.vertices))
low.data.transform(Matrix.Translation((-(min(xs) + max(xs)) / 2, -(min(ys) + max(ys)) / 2, -min(zs))))
low.name = low.data.name = "Model"
if fbx:
    # The baked textures go inside the file, as they do in a GLB.
    for node in (color, metal, rough, normal):
        node.image.pack()
    bpy.ops.export_scene.fbx(filepath=dst, use_selection=True, path_mode="COPY", embed_textures=True,
                             mesh_smooth_type="FACE", use_tspace=True, apply_scale_options="FBX_SCALE_UNITS")
else:
    bpy.ops.export_scene.gltf(filepath=dst, export_format="GLB", use_selection=True, export_tangents=True,
                              export_image_format="AUTO", export_yup=True)
say("finished: %d triangles, %dx%d textures" % (count(low), size, size))
