# Cycles lid and lash passes. Run from the repository root.
import bpy
import struct
import random
import sys
from pathlib import Path
from math import sin, cos, exp, sqrt, pi

root = Path(__file__).resolve().parents[2]
out = root / 'obj' / 'realism' / 'frames'
out.mkdir(parents=True, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = 'CYCLES'
scene.cycles.samples = 256
# The denoiser erased pores and fine skin grain at this resolution.
scene.cycles.use_denoising = False
scene.cycles.max_bounces = 2
scene.render.use_persistent_data = True
scene.render.resolution_x = scene.render.resolution_y = 320
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = 'PNG'
scene.view_settings.view_transform = 'AgX'
scene.view_settings.look = 'AgX - Medium High Contrast'
scene.world = bpy.data.worlds.new('Studio')
scene.world.color = (.28, .24, .23)
bpy.ops.object.camera_add(location=(0, 0, 6))
scene.camera = bpy.context.object
scene.camera.data.type = 'ORTHO'
scene.camera.data.ortho_scale = 2.51

def light(x, y, z, power, width, height, tint):
    bpy.ops.object.light_add(type='AREA', location=(x,y,z))
    lamp = bpy.context.object
    lamp.rotation_euler = (-lamp.location).to_track_quat('-Z','Y').to_euler()
    lamp.data.shape = 'RECTANGLE'
    lamp.data.size, lamp.data.size_y = width, height
    lamp.data.energy, lamp.data.color = power, tint

light(-3.1, 3.7, 5, 331, 2.35, 1.55, (1, .95, .89))
light(4, -.3, 4, 82, 4, 4, (.78, .88, 1))
light(-1, -4, 3, 55, 2, 2, (1, .78, .7))

def material(name, roughness, color=None):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    bs = nodes.get('Principled BSDF')
    bs.inputs['Roughness'].default_value = roughness
    if color:
        bs.inputs['Base Color'].default_value = (*color,1)
    else:
        attr = nodes.new('ShaderNodeVertexColor')
        attr.layer_name = 'Tint'
        links.new(attr.outputs[0], bs.inputs['Base Color'])
    if name == 'Skin':
        # Texture in lid UVs (world-scaled), so detail is isotropic and sticks to the
        # skin as the lid opens instead of swimming through bounding-box coordinates.
        uv = nodes.new('ShaderNodeTexCoord').outputs['UV']
        def node(kind, **values):
            n = nodes.new(kind)
            for key, v in values.items():
                n.inputs[key].default_value = v
            return n
        def math(op, *args):
            n = nodes.new('ShaderNodeMath')
            n.operation = op
            for socket, v in zip(n.inputs, args):
                if isinstance(v, (int, float)): socket.default_value = v
                else: links.new(v, socket)
            return n.outputs[0]
        def texture(scale, detail, stretch=(1,1,1)):
            mapping = node('ShaderNodeMapping')
            mapping.inputs['Scale'].default_value = stretch
            links.new(uv, mapping.inputs['Vector'])
            n = node('ShaderNodeTexNoise', Scale=scale, Detail=detail)
            links.new(mapping.outputs[0], n.inputs['Vector'])
            return n.outputs['Fac']
        # Soft mottling and patches of redness over the painted vertex tint.
        mottle = texture(7, 3)
        flush = texture(3.2, 2, (1, 1.6, 1))
        light = nodes.new('ShaderNodeMix')
        light.data_type, light.blend_type = 'RGBA', 'MULTIPLY'
        light.inputs[0].default_value = 1
        links.new(attr.outputs[0], light.inputs[6])
        gain = node('ShaderNodeCombineColor')
        # Broad mottling plus fine colour grain a few pixels across.
        level = math('MULTIPLY_ADD', mottle, .24, math('MULTIPLY_ADD', texture(45, 3), .22, .78))
        for i in range(3): links.new(level, gain.inputs[i])
        links.new(gain.outputs[0], light.inputs[7])
        patches = node('ShaderNodeMapRange', **{'From Min': .45, 'From Max': .7})
        links.new(flush, patches.inputs['Value'])
        red = nodes.new('ShaderNodeMix')
        red.data_type, red.blend_type = 'RGBA', 'MULTIPLY'
        links.new(math('MULTIPLY', patches.outputs[0], .35), red.inputs[0])
        links.new(light.outputs[2], red.inputs[6])
        red.inputs[7].default_value = (1, .84, .82, 1)
        links.new(red.outputs[2], bs.inputs['Base Color'])
        # Pores, faint creases running along the lid and fine grain, sized to survive
        # the 320 px render (a pixel is about .008 units).
        pores = node('ShaderNodeTexVoronoi', Scale=65)
        pores.feature = 'SMOOTH_F1'
        links.new(uv, pores.inputs['Vector'])
        creases = texture(16, 4, (1, 8, 1))
        grain = texture(80, 3)
        height = math('ADD', math('MULTIPLY', pores.outputs['Distance'], .6),
                      math('ADD', math('MULTIPLY', creases, .7), math('MULTIPLY', grain, .4)))
        bump = node('ShaderNodeBump', Strength=.42, Distance=.01)
        links.new(height, bump.inputs['Height'])
        links.new(bump.outputs[0], bs.inputs['Normal'])
        # Patchy sheen: some areas oilier, others drier.
        links.new(math('MULTIPLY_ADD', texture(18, 2), .16, roughness - .08), bs.inputs['Roughness'])
        bs.inputs['Specular IOR Level'].default_value = .42
        bs.inputs['Subsurface Weight'].default_value = .24
        bs.inputs['Subsurface Scale'].default_value = .06
        bs.inputs['Subsurface Radius'].default_value = (1, .35, .2)
    return mat

skin = material('Skin', .49)
eye = material('Globe', .12, (.6,.6,.6))
hair = material('Lashes', .54, (.016, .007, .005))
wet = material('Tear line', .18, (.54,.186,.152))

def grid(name, rows, cols, sample, mat, reverse=False):
    points, colors, faces = [], [], []
    for j in range(rows+1):
        for i in range(cols+1):
            point, color = sample(i/cols, j/rows)
            points.append(point)
            colors.extend((*color, 1))
            if i and j:
                k = len(points)-1
                face = (k-cols-2, k-cols-1, k, k-1)
                faces.append(face[::-1] if reverse else face)
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(points, [], faces)
    mesh.update()
    attr = mesh.color_attributes.new(name='Tint', type='FLOAT_COLOR', domain='POINT')
    attr.data.foreach_set('color', colors)
    # UVs in world units (2.84 wide, 1.65 deep) so skin detail is not stretched.
    uv = mesh.uv_layers.new(name='UV')
    coords = []
    for loop in mesh.loops:
        k = loop.vertex_index
        coords.extend(((k % (cols+1))/cols*2.84, (k // (cols+1))/rows*1.65))
    uv.data.foreach_set('uv', coords)
    mesh.materials.append(mat)
    for f in mesh.polygons:
        f.use_smooth = True
    obj = bpy.data.objects.new(name,mesh)
    scene.collection.objects.link(obj)
    return obj

def sat(x):
    return max(0,min(1,x))

def mix(a,b,t):
    return tuple(v+(w-v)*sat(t) for v,w in zip(a,b))

R = 1.26
bpy.ops.mesh.primitive_uv_sphere_add(segments=128,ring_count=64,radius=R)
ball = bpy.context.object
ball.data.materials.append(eye)

def curve_group(name,mat):
    data = bpy.data.curves.new(name,'CURVE')
    data.dimensions='3D'
    data.bevel_depth=.01
    data.bevel_resolution=2
    data.materials.append(mat)
    obj=bpy.data.objects.new(name,data)
    scene.collection.objects.link(obj)
    return obj

def strand(obj, points):
    spline=obj.data.splines.new('POLY')
    spline.points.add(len(points)-1)
    for p,(x,y,z,r) in zip(spline.points,points):
        p.co=(x,y,z,1)
        p.radius=r

def lids(openness,twitch):
    rng=random.Random(437)
    lashes=curve_group('Cilia',hair)
    tears=curve_group('Waterline',wet)
    parts=[lashes,tears]
    for side in (1,-1):
        def edge(x):
            u=x/1.065
            arch=max(0,1-u*u)**.76
            seam=.078*u-.035+.032*sin(u*4)-.204*arch + twitch*arch*(.65+.5*u)
            return seam + openness*arch*(.604*(1-.19*u) if side==1 else -.141*(1+.32*u))
        def point(x,t):
            y=edge(x)+side*1.65*t
            arch=max(0,1-(x/1.19)**2)
            d=R*R-x*x-y*y
            z=sqrt(d) if d>.49 else .70*exp((d-.49)/.98)
            depth=.73-.13*x*x+.1*y
            # Smoothly blend the socket into the brow and cheek.
            z=.5*(z+depth+sqrt((z-depth)**2+.09)) + .083 + .093*(1-exp(-t*42))
            fold=t-(.221-.092*openness)*(.65+.35*arch)
            if side==1:
                z+=arch*(.042*exp(-((t-.055)/.05)**2)-.044*exp(-(fold/.025)**2))
            else:
                z+=arch*(.032*exp(-((t-.058)/.046)**2)-.028*exp(-((t-.175)/.036)**2))
            # Keep the entire lid outside the rotating corneal bulge.
            z=max(z, sqrt(max(.01,R*R-x*x-y*y))+.085+.058*(1-exp(-t*28)))
            z+=.15*sat(t*2.6) * (1-exp(-t*10)) + .004*sin(32*x+13*t)*sin(27*t)
            return x,y,z
        def surface(u,t):
            x=(u-.5)*2.84
            arch=max(0,1-(x/1.19)**2)
            fold=t-(.221-.092*openness)*(.65+.35*arch)
            base=(.5,.25,.175)
            # Per-vertex random jitter smeared into streaks across the stretched grid; the
            # material now adds mottling. The draw is kept so lash placement is unchanged.
            rng.uniform(-1,1)
            shade=.94+.056*sin(8*x+3*t)
            if side==1:
                shade-=arch*(.38*exp(-(fold/.026)**2)+.19*exp(-((fold-.04)/.11)**2))
            else:
                shade-=.16*arch*exp(-((t-.15)/.11)**2)+.076*exp(-((t-.173-.008*sin(x*7))/.009)**2)*arch
            # Fine lower lid folds and uneven capillary colour.
            fine=.52*t+.035*sin(3*x)+.005*cos(17*x)
            if side<0:
                shade-=arch*(.09*exp(-((fine-.108)/.006)**2)+.055*exp(-((fine-.147)/.004)**2))
            tint=.05*sin(5*x+3*t)
            base=(base[0]*shade,base[1]*shade*(1+tint),base[2]*shade*(1+.65*tint))
            color=mix(base,(.345,.099,.077),exp(-(t/.035)**2))
            return point(x,t),color
        parts.append(grid('Lid',84,144,surface,skin,side<0))
        strand(tears,[(*point(i/100,.003),(.75 if side==1 else 1.04)) for i in range(-104,107)])
        if side==1:
            strand(lashes,[(*point(i/100,.009),1.24*(1-(i/110)**4)) for i in range(-100,104)])
        for i in range(142 if side==1 else 86):
            u=-.86+1.83*rng.random()
            x,y,z=point(u*1.065,rng.uniform(.004,.017))
            length=rng.uniform(.19,.40)*(.84+.24*u)*(1 if side==1 else .52)
            slope=.95*u+.24*sin(32*u)+rng.uniform(-.17,.17)
            lift=(2*openness-1 if side==1 else -1)*rng.uniform(.56,1)
            width=rng.uniform(.39,.91)*(1 if side==1 else .56)
            strand(lashes,[(x+slope*length*t,y+length*(lift*t*t-.28*t),
                            z+length*(1.5*t-.58*t*t),width*(1-t**1.4)) for t in (0,.2,.4,.6,.8,1)])
    return parts



scene.render.film_transparent=True
scene.render.image_settings.color_mode='RGBA'
# The globe occludes light but its camera-facing pixels are transparent.
ball.is_holdout=True
def render(index, op, twitch):
    parts=lids(op,twitch)
    scene.render.filepath=str(out / ('%03d.png'%index))
    bpy.ops.render.render(write_still=True)
    for obj in parts:
        data=obj.data
        bpy.data.objects.remove(obj,do_unlink=True)
        if isinstance(data,bpy.types.Mesh): bpy.data.meshes.remove(data)
        else: bpy.data.curves.remove(data)
if '--sample' in sys.argv:
    render(30,1,0)
    render(0,0,0)
else:
    for i in range(31):
        render(i,i/30,0)
    for i in range(1,21):
        render(30+i,0,(-1 if i%2 else 1)*((i+1)//2)*.009)
    with (out.parent/'Layers.bin').open('wb') as f:
        for i in range(51):
            data=(out/('%03d.png'%i)).read_bytes()
            f.write(struct.pack('<i',len(data)))
            f.write(data)
