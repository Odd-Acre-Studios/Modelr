"""Renders an opened .blend as it was set up, one picture of its current frame.  blender -b <file> -P this -- <out.png>"""
import sys

import bpy

scene = bpy.context.scene
if scene.camera is None:
    print("[modelr] This file has no camera, so there is no render of it, only the preview.")
else:
    scene.render.filepath = sys.argv[-1]
    scene.render.use_file_extension = False
    if hasattr(scene.render.image_settings, "media_type"):
        scene.render.image_settings.media_type = "IMAGE"
    scene.render.image_settings.file_format = "PNG"
    if scene.render.engine == "CYCLES":
        scene.cycles.device = "GPU"
    bpy.ops.render.render(write_still=True)
