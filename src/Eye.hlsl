// Orthographic camera, +Z toward the viewer, +Y down. Studio lighting in camera space.
cbuffer State : register(b0) {
    float2 gaze;
    float opening;
    float pupil;
    float seconds;
    float blend;
};
Texture2D<float4> skin : register(t0);
Texture2D<float4> adjacent : register(t1);
RWTexture2D<unorm float4> result : register(u0);

float square(float x) { return x*x; }
float bell(float x) { return rcp(1+x*x); }
float hash(float2 p) {
    float3 q=frac(p.xyx*float3(.1031,.103,.0973));
    q+=dot(q,q.yzx+33.33);
    return frac((q.x+q.y)*q.z);
}
float noise(float2 p) {
    float2 f=frac(p), i=floor(p);
    f=f*f*(3-2*f);
    return lerp(lerp(hash(i),hash(i+float2(1,0)),f.x),
                lerp(hash(i+float2(0,1)),hash(i+1),f.x),f.y);
}

// Stretch a fixed tissue pattern from the pupil margin to the limbus.
// Multiple depths of irregular strands surround the darker spaces beneath the collarette.
float3 tissue(float2 p, float r, float diameter) {
    float v=saturate((r-diameter)/(1-diameter));
    float2 unit=p/max(r,.001);
    float3 blue=float3(.215,.413,.44);
    float3 amber=float3(.59,.393,.15);
    float sector=noise(unit*5.3);
    float fold=noise(unit*19+3.5*v);
    float warp=.022*(fold-.5)+.064*(sector-.5)+.009*sin(34*v+sector*21);
    float2 dir=unit+float2(-unit.y,unit.x)*warp;
    float rough=noise(dir*46+v);
    float rim=.224+.21*(sector-.5)+.13*(rough-.5)+.046*sin(21*unit.x);
    float fibre=noise(dir*33+1.3*v)*.55+noise(dir*89+v*2.2)*.3+noise(dir*171+v*4)*.15;
    float ridge=bell((v-rim)*55);
    float crypt=smoothstep(.42,.79,noise(dir*16+v*3.6))*bell((v-rim+.07)*8);
    float ring=1-.24*bell((v-.69+.016*fold)*91)-.16*bell((v-.75+.05*sector)*85);
    float gold=1-smoothstep(rim-.21,rim+.15,v);
    float3 hue=lerp(blue,float3(.31,.435,.356),smoothstep(.33,.92,sector));
    hue=lerp(hue,amber,gold*(.4+.62*rough));
    float rays=.47+1.09*fibre+.46*(rough-.5)+.24*(fold-.5);
    float intensity=rays*(.62+.45*sin(3.14159*v))*ring+.27*ridge-.39*crypt;
    intensity*=.94+.29*p.y+.165*p.x;
    float3 iris=hue*intensity+float3(.025,.048,.061);
    iris=lerp(iris,float3(.034,.068,.091),smoothstep(.74+.07*rough,.995,r));
    float fringe=.014*noise(dir*34);
    float3 black=float3(.012,.018,.025);
    return lerp(black,iris,smoothstep(diameter-.006,diameter+.031+fringe,r));
}

float vessels(float2 p) {
    float d=abs(p.x);
    float w=noise(p*11)-.5;
    float v=p.y+.043*w+.072*noise(p*4)+.014*noise(p*32);
    float a=0;
    [unroll] for(int j=0;j<5;j++) {
        float s=hash(float2(17+j,sign(p.x)));
        float y=v-(j-2)*.133-(s-.5)*.38*(1.1-d)+.031*sin(15*d+s*50);
        float branch=y-max(0,.88-d)*(.67-s);
        a+=(.23+s*.57)*(bell(y*272)+.69*bell(branch*310));
    }
    return saturate(a)*smoothstep(.49,.99,d);
}

float3 room(float3 normal, float top, float2 uv, float limbus) {
    // Reflected sky and the window mullions bend around the corneal cap.
    float3 ray=reflect(float3(0,0,-1),normal);
    float2 q=ray.xy-float2(-.364,-.402)+.003*float2(sin(seconds*1.35),cos(seconds*.83));
    q=float2(q.x-.17*q.y,q.y+.17*q.x);
    float sky=bell((ray.y+.34)*7)*bell(ray.x*1.1);
    float edge=max(abs(q.x)/.187,abs(q.y)/.128);
    float panes=1-smoothstep(.76,1.07,edge);
    panes*=1-.59*smoothstep(.01,.11,q.y+.065*noise(q*24));
    panes*=1-.94*limbus;
    panes*=smoothstep(.007,.026,abs(q.x-.038))*smoothstep(.003,.021,abs(q.y+.021));
    float pointLight=1-smoothstep(.01,.043,length(q-float2(.215,-.052)));
    pointLight*=1-limbus;
    float side=bell((ray.x-.68)*16)*bell((ray.y+.11)*5);
    float3 reflection=float3(.077,.115,.158)*(sky+.76*side);
    reflection+=float3(.91,.986,1.04)*(panes+pointLight);
    reflection+=float3(.048,.066,.089)*bell((ray.x-.05)*3)*bell((ray.y-.64)*16);
    float lashes=noise(float2(uv.x*105+uv.y*6,2));
    return reflection*smoothstep(.0,.129,top)*(.74+.26*smoothstep(.0,.235,top+lashes*.06));
}

float3 globe(float2 uv) {
    float u=uv.x/1.065;
    float arch=pow(saturate(1-u*u),.76);
    float seam=-.078*u+.035-.032*sin(4*u)+.204*arch;
    float top=uv.y-seam+opening*arch*.604*(1-.19*u);
    float bottom=seam+opening*arch*.141*(1+.32*u)-uv.y;
    float3 axis=normalize(float3(gaze/101.99,sqrt(max(.01,1.26*1.26-dot(gaze,gaze)/10402))));
    float3 right=normalize(cross(float3(0,1,0),axis));
    float3 down=cross(axis,right);
    float3 sphere=float3(uv,sqrt(max(.001,1.26*1.26-dot(uv,uv))));
    float2 sclera=float2(dot(sphere,right),dot(sphere,down));
    float3 base=float3(.885,.872,.85);
    float vein=vessels(sclera);
    base-=float3(.027,.179,.146)*vein;
    base+=float3(.006,-.063,-.06)*smoothstep(.48,.92,abs(sclera.x));
    base+=.032*(noise(13*sclera)-.5);
    float3 normal=normalize(sphere);
    // Refract onto a recessed iris plane through a convex second sphere.
    float3 centre=axis*.562;
    float2 delta=uv-centre.xy;
    float3 cap=float3(uv,centre.z+sqrt(max(.001,.798*.798-dot(delta,delta))));
    float3 cn=normalize(cap-centre);
    float3 ray=refract(float3(0,0,-1),cn,1.0/1.366);
    float3 hit=cap+ray*((1.093-dot(axis,cap))/min(-.01,dot(ray,axis)));
    float2 p=float2(dot(hit,right),dot(hit,down))/.443;
    float r=length(p);
    float edge=smoothstep(.928,1.074,r+.018*noise(p*31));
    if(r<1.08) {
        float3 iris=tissue(p,r,pupil);
        base=lerp(iris,base,edge);
        normal=normalize(lerp(cn,normal,smoothstep(.88,1.08,r)));
    }
    float tear=smoothstep(.822,.942,-uv.x+.047*sin(uv.y*22)+.015*noise(uv*30));
    base=lerp(base,float3(.87,.405,.344)+.12*noise(uv*36)+.117*bell((length((uv+float2(.973,-.109))*float2(1,1.5))-.064)*57),tear);
    float shade=(1-.51*bell(top*8.5)-.1*bell(bottom*17))*(.83+.17*normal.z);
    shade*=1-.28*square(uv.x*.94);
    float3 light=base*shade*(1-.081*noise(float2(uv.x*53+uv.y*9,1))*bell(top*7));
    light+=room(normal,top,uv,edge);
    // Waterline, tiny broken highlights and the inner tear duct.
    float wet=bell((bottom-.009)*158)*(.042+.39*pow(noise(float2(uv.x*27,0)),3));
    wet+=tear*.34*bell((top-.031)*120);
    return light+float3(.86,.95,1)*wet;
}

[numthreads(8,8,1)]
void main(uint3 id : SV_DispatchThreadID) {
    float2 xy=(float2(id.xy)+.5)/320.0-.5;
    float alpha=saturate((.5-length(xy))*320);
    float4 a=skin[id.xy].bgra, b=adjacent[id.xy].bgra;
    float4 lid=lerp(float4(a.rgb*a.a,a.a),float4(b.rgb*b.a,b.a),blend);
    float3 color=lid.rgb;
    if(lid.a < .999 && alpha>0) {
        float3 sum=0;
        [unroll] for(int i=0;i<4;i++) {
            float2 offset=float2(i&1,i>>1)*.5-.25;
            sum+=globe((xy+offset/320.0)*2.51);
        }
        color+=sum*.25*(1-lid.a);
    }
    result[id.xy]=float4(saturate(color.bgr)*alpha,alpha);
}
