"""Runs before a person's own script: turns on the add-ons it may use, and the Mac's graphics for Cycles. What can't be turned
on is said and left: the script may not need it. Not Blender's own --addons, which starts them before their settings exist."""
import sys

import addon_utils
import bpy

for name in ("rigify", "bl_ext.blender_org.mpfb", "bl_ext.blender_org.mixamo_rig"):
    try:
        if addon_utils.enable(name, default_set=True) is None:
            print("[modelr] The add-on", name, "couldn't be turned on.")
    except Exception as problem:  # an add-on can fail in any way it likes
        print("[modelr] The add-on", name, "couldn't be turned on:", problem)

if sys.platform == "darwin":
    try:
        cycles = bpy.context.preferences.addons["cycles"].preferences
        cycles.compute_device_type = "METAL"
        cycles.get_devices()
        for device in cycles.devices:
            device.use = device.type == "METAL"
    except Exception as problem:
        print("[modelr] Cycles can't use the graphics chip here:", problem)
