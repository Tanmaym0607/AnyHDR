cbuffer Controls : register(b0) {
    float gamma; float paper; float peak; float expansion;
    float threshold; float rolloff; float midtone; float shadow;
    float contrast; float saturation; float blackLift; float comparison;
    float sourceWhite; float linearInput; float pattern; float nativeInput;
    float intensity; float gamut; float strength; float floorNits;
    float fade; float hdrReference; float adaptive; float historyWeight;
    float displayPeak; float pqOutput; float fullFrame; float panelValid;
    float4 panelR;float4 panelG;float4 panelB;float4 windowColor;
};
Texture2D<float4> source : register(t0);
Texture2D<float> scene : register(t1);
static const float3 Luma=float3(.2126,.7152,.0722);
float3 to2020(float3 c) {
    return mul(float3x3(.627404,.329283,.043313,.069097,.919540,.011363,.016391,.088013,.895596),c);
}
float shoulder(float n,float limit,float knee) {
    float d=max(0,n-knee), span=limit-knee;
    return min(n,knee)+span*d/max(span+d,1e-8);
}
float3 finishColor(float3 rgb,float y,float n,float weight){
    n*=1-weight*floorNits/(n+floorNits+1e-8);
    float t=saturate((n-paper)/max(peak-paper,1));
    float gain=saturation*(1-weight*fade*t*t*(3-2*t));
    float3 chroma=rgb/y-1;
    float color=saturate((max(chroma.x,max(chroma.y,chroma.z))-.75)/1.25);
    chroma*=n*gain*(1+.25*gamut*color*color);
    // Compress the chroma radius smoothly near the BT.2020 boundary, retaining signed scRGB.
    float3 d=to2020(chroma);
    float radius=max(-min(d.x,min(d.y,d.z))/max(n,1e-6),max(d.x,max(d.y,d.z))/max(peak-n,1e-6));
    float fit=radius>.94?shoulder(radius,1,.94)/max(radius,1e-8):1;
    return (n+fit*chroma)/80;
}
float3 correctHdr(float3 rgb){
    float y=dot(rgb,Luma);
    if(strength==0||comparison<1.5||y<=1e-8)return rgb;
    float z=pow(max(y*80/hdrReference,0),contrast);
    z*=1+(shadow-1)*pow(saturate(1-z),4);
    float n=shoulder(z*paper*midtone,peak,peak*(1-.18*rolloff));
    return lerp(rgb,finishColor(rgb,y,n,1),strength);
}
struct Vertex { float4 position:SV_Position; float2 uv:TEXCOORD0; };
Vertex VS(uint id:SV_VertexID) {
    Vertex v; v.uv=float2((id<<1)&2,id&2);v.position=float4(v.uv*float2(2,-2)+float2(-1,1),0,1);return v;
}
float decode(float x){return x<=.04045?x/12.92:pow((x+.055)/1.055,2.4);}
float encode(float x){return x<=.0031308?x*12.92:1.055*pow(x,1.0/2.4)-.055;}
float response(float x){return gamma==0?decode(x):pow(x,gamma);}
float channel(float x){
    x=saturate(x);
    if(comparison<.5||gamma==0)return linearInput>.5?x:decode(x);
    return response(linearInput>.5?encode(x):x);
}
float neighborY(int2 pos,int2 end){
    return dot(source.Load(int3(clamp(pos,0,end),0)).rgb,Luma)*80/sourceWhite;
}
float surroundMax(int2 pos,int2 end,int r){
    return max(max(neighborY(pos+int2(r,0),end),neighborY(pos-int2(r,0),end)),
               max(neighborY(pos+int2(0,r),end),neighborY(pos-int2(0,r),end)));
}
// Preserve the base response. A bright side of a boundary suppresses expansion.
float localWeight(int2 pos,float center){
    uint w,h;source.GetDimensions(w,h);
    int2 end=int2(w,h)-1;
    int r=clamp((int)(h/180),2,12);
    float inner=smoothstep(.08,.65,center-surroundMax(pos,end,r));
    float outer=smoothstep(.08,.65,center-surroundMax(pos,end,3*r));
    return outer*(.35+.65*inner);
}
float4 processFrame(Vertex v,bool simple) {
    float3 input=source.Load(int3(v.position.xy,0)).rgb;
    if(!simple&&pattern==0){
        if(nativeInput>.5)return float4(correctHdr(input),1);
        if(linearInput>.5&&(comparison<.5||(comparison==1&&gamma==0)))return float4(input,1);
    }
    if(!simple&&pattern>3.5){float n=floor(v.uv.x*32)/31*1.2*peak/80;return float4(n,n,n,1);}
    if(!simple&&pattern>2.5){
        float x=v.uv.x*paper/80;float3 rgb=v.uv.y<.25?float3(x,0,0):v.uv.y<.5?float3(0,x,0):v.uv.y<.75?float3(0,0,x):float3(x,x,x);return float4(rgb,1);
    }
    if(!simple&&pattern>1.5){static const float patches[12]={0,1,10,80,100,200,400,600,800,1000,1400,2000};float n=patches[min(11,(int)(v.uv.x*12))]/80;return float4(n,n,n,1);}
    if(!simple&&pattern>.5){
        // top: grayscale; middle: near-black steps; bottom: fixed 80/200/400/1000-nit patches.
        if(v.uv.y>.67){float n=v.uv.x<.25?80:v.uv.x<.5?paper:v.uv.x<.75?400:peak;return float4(n/80,n/80,n/80,1);}
        float e=v.uv.y>.33?floor(v.uv.x*16)/15*.1:v.uv.x;
        input=float3(e,e,e);
    } else if(simple||linearInput>.5)input/=sourceWhite/80;
    // Pattern is encoded SDR even when capture is scRGB.
    float3 rgb=pattern>.5?float3(comparison<.5?decode(input.r):response(input.r),comparison<.5?decode(input.g):response(input.g),comparison<.5?decode(input.b):response(input.b)):float3(channel(input.r),channel(input.g),channel(input.b));
    if(simple)rgb=saturate(input);
    if(!simple&&comparison<1.5)return float4(rgb*sourceWhite/80,1);
    float y=dot(rgb,float3(.2126,.7152,.0722));
    if(y<=1e-8)return float4(comparison>1.5?blackLift/80:0,comparison>1.5?blackLift/80:0,comparison>1.5?blackLift/80:0,1);
    float z=pow(saturate(y),contrast);
    z*=1+(shadow-1)*pow(saturate(1-z),4);
    z=z*midtone/(1+z*(midtone-1));
    z=simple?saturate(y):lerp(saturate(y),z,intensity);
    float t=pow(saturate((z-threshold)/(1-threshold)),rolloff);
    float boost=expansion*intensity;
    [branch] if(!simple && windowColor.w>.5 && t>0)
        boost*=localWeight(int2(v.position.xy),dot(input,Luma));
    [branch] if(!simple&&adaptive>.5)boost*=scene.Load(int3(0,0,0));
    float n=blackLift+(paper-blackLift)*z+(peak-paper)*boost*t*t*(3-2*t);
    float3 original=rgb;
    rgb=y+saturation*(rgb-y);
    rgb*=n/y;
    float a=1;
    [unroll] for(int i=0;i<3;i++){if(rgb[i]>peak)a=min(a,(peak-n)/max(rgb[i]-n,1e-8));if(rgb[i]<0)a=min(a,n/max(n-rgb[i],1e-8));}
    rgb=clamp(n+saturate(a)*(rgb-n),0,peak);
    float mixAmount=max(strength,gamut);
    [branch] if(!simple&&mixAmount>0)
        return float4(lerp(rgb/80,finishColor(original,y,n,strength/mixAmount),mixAmount),1);
    return float4(rgb/80,1);
}

float3 pq(float3 nits){
    float3 t=pow(saturate(nits/10000),2610.0/16384);
    return pow((3424.0/4096+2413.0/128*t)/(1+2392.0/128*t),2523.0/32);
}
// A spatial highlight needs a bright center with darker surrounds. Diffuse white
// fields, edges with a bright side, and ordinary midtones retain the source white.
float4 displayFrame(float4 c,int2 pos){
    // Only on the display branch of a confirmed, neutral SDR window.
    if(pattern==0 && nativeInput<.5 && comparison==1 && linearInput>.5 && gamma==0 && (panelB.w>0 || panelR.w>0 || windowColor.x>0 || windowColor.y>0)){
        float y=dot(c.rgb,Luma)*80/sourceWhite;
        bool sdr=all(c.rgb>=0)&&all(c.rgb<=sourceWhite/80*1.001);
        if(y>0 && y<.25 && sdr){
            if(panelB.w>0){
                float reference=pow(encode(y),panelB.w);
                c.rgb*=lerp(1,reference/y,.70*windowColor.z*(1-smoothstep(.03,.25,y)));
            }
            if(panelR.w>0){
                float toe=1-smoothstep(panelG.w,max(.035,4*panelG.w),y);
                c.rgb*=1-panelR.w*toe;
            }
        }
        if(sdr&&windowColor.x>0){
            // Linear P3 D65 to linear scRGB. Keep negative extended components until output mapping.
            c.rgb+=windowColor.z*float3(.224940*(c.r-c.g),.042057*(c.g-c.r),.019638*(c.b-c.r)+.078636*(c.b-c.g));
        }
        [branch] if(sdr&&windowColor.y>0&&y>.72){
            uint w,h;source.GetDimensions(w,h);
            int2 end=int2(w,h)-1;
            int r=clamp((int)(h/180),2,12);
            float surround=surroundMax(pos,end,r);
            float pointWeight=smoothstep(.72,1,y)*smoothstep(.22,.78,y-surround);
            c.rgb*=1+windowColor.y*windowColor.z*pointWeight;
        }
    }
    // Only the display branch sees panel limits. Calibration patterns bypass trimming.
    if(displayPeak>0&&pattern==0&&comparison>1.5&&(nativeInput<.5||strength>0)){
        float3 panel=panelValid>0?float3(dot(c.rgb,panelR.xyz),dot(c.rgb,panelG.xyz),dot(c.rgb,panelB.xyz)):to2020(c.rgb);
        float y=dot(c.rgb,Luma);
        float lo=min(panel.x,min(panel.y,panel.z));
        if(lo<0&&y>0){
            float fit=y/(y-lo);
            c.rgb=lerp(y,c.rgb,fit);panel=lerp(y,panel,fit);
        }
        float high=80*max(panel.x,max(panel.y,panel.z));
        float knee=fullFrame>0?clamp(fullFrame,.6*displayPeak,.8*displayPeak):.8*displayPeak;
        if(high>knee)c.rgb*=shoulder(high,displayPeak,knee)/high;
    }
    [branch] if(pqOutput>.5)c.rgb=pq(to2020(c.rgb)*80);
    return c;
}
float4 PS(Vertex v):SV_Target {return displayFrame(processFrame(v,false),int2(v.position.xy));}
float4 NaturalPS(Vertex v):SV_Target {return processFrame(v,true);}
struct Outputs { float4 display:SV_Target0; float4 master:SV_Target1; };
Outputs Dual(Vertex v){
    Outputs o;o.master=processFrame(v,false);o.display=displayFrame(o.master,int2(v.position.xy));return o;
}

// A single group reduces 1024 deterministic point samples, with no CPU synchronization.
RWTexture2D<float> history : register(u0);
groupshared float sums[256];
[numthreads(16,16,1)]
void Analyze(uint3 id:SV_GroupThreadID,uint i:SV_GroupIndex){
    uint w,h;source.GetDimensions(w,h);
    float total=0;
    [unroll]for(uint k=0;k<4;k++){
        uint2 cell=id.xy+16*uint2(k%2,k/2);
        uint2 xy=((cell*2+1)*uint2(w,h))/64;
        total+=saturate(dot(source.Load(int3(xy,0)).rgb,Luma)*80/sourceWhite);
    }
    sums[i]=total;
    GroupMemoryBarrierWithGroupSync();
    [unroll]for(uint step=128;step>0;step>>=1){
        if(i<step)sums[i]+=sums[i+step];
        GroupMemoryBarrierWithGroupSync();
    }
    if(i==0){
        float average=sums[0]/1024;
        float target=1-.65*smoothstep(.15,.75,average);
        float prior=historyWeight>0?history[uint2(0,0)]:target;
        // Snap large scene cuts. A dead band suppresses sample jitter within a shot.
        history[uint2(0,0)]=abs(target-prior)>.4?target:
            abs(target-prior)<.005?prior:lerp(target,prior,historyWeight);
    }
}

// Sparse evidence only. Count luminances substantially above the current SDR white.
[numthreads(16,16,1)]
void ProbeRange(uint3 id:SV_GroupThreadID,uint i:SV_GroupIndex){
    uint w,h;source.GetDimensions(w,h);
    float count=0;
    [unroll]for(uint k=0;k<4;k++){
        uint2 cell=id.xy+16*uint2(k%2,k/2);
        uint2 xy=((cell*2+1)*uint2(w,h))/64;
        float y=dot(source.Load(int3(xy,0)).rgb,Luma)*80;
        count+=(y>1.35*sourceWhite)?1:0;
    }
    sums[i]=count;
    GroupMemoryBarrierWithGroupSync();
    [unroll]for(uint s=128;s>0;s>>=1){
        if(i<s)sums[i]+=sums[i+s];
        GroupMemoryBarrierWithGroupSync();
    }
    if(i==0)history[uint2(0,0)]=sums[0];
}

// Single 32 by 32 sparse grid. 64 linear bins over the first 4% of SDR white.
// Reuse the range probe's asynchronous result. No separate desktop capture.
groupshared uint bins[64], neutral[64], highlights, unsafeRange, extended, avgY;
[numthreads(16,16,1)]
void ProbeShadows(uint3 id:SV_GroupThreadID,uint i:SV_GroupIndex){
    if(i<64){bins[i]=0;neutral[i]=0;}
    if(i==0){highlights=0;unsafeRange=0;extended=0;avgY=0;}
    GroupMemoryBarrierWithGroupSync();
    uint w,h;source.GetDimensions(w,h);
    [unroll]for(uint k=0;k<4;k++){
        uint2 cell=id.xy+16*uint2(k%2,k/2);
        uint2 xy=((cell*2+1)*uint2(w,h))/64;
        float3 c=source.Load(int3(xy,0)).rgb*80/sourceWhite;
        float y=dot(c,Luma);
        InterlockedAdd(avgY,(uint)(saturate(y)*65535));
        if(y>1.35)InterlockedAdd(extended,1);
        if(any(c>1.02)||any(c<-.002))InterlockedAdd(unsafeRange,1);
        if(y>.12)InterlockedAdd(highlights,1);
        if(y>=0&&y<.04){
            uint b=min(63,(uint)(y*1600));
            InterlockedAdd(bins[b],1);
            if(max(c.x,max(c.y,c.z))-min(c.x,min(c.y,c.z))<.0009)InterlockedAdd(neutral[b],1);
        }
    }
    GroupMemoryBarrierWithGroupSync();
    if(i==0){
        uint below=0,j=0;
        [loop]while(j<19){if(below+bins[j]>=16)break;below+=bins[j];j++;}
        float score=0;
        // Avoid dark themes with one flat fill, true black bars, flat fog and sparse noise.
        if(j>=2&&j<19&&below<=3&&unsafeRange==0&&highlights>=42&&bins[j]>=52&&bins[j]<512){
            uint detail=0,occupied=0;
            [loop]for(uint n=j+2;n<64;n++){detail+=bins[n];if(bins[n]>=2)occupied++;}
            score=smoothstep(.70,.96,float(neutral[j])/bins[j])*smoothstep(40,120,float(bins[j]))
                *smoothstep(20,70,float(detail))*smoothstep(4,10,float(occupied));
        }
        history[uint2(0,0)]=extended;
        history[uint2(1,0)]=score>0?(j+.5)/1600:0;
        history[uint2(2,0)]=score;
        history[uint2(3,0)]=unsafeRange>0?-1:avgY/(65535.0*1024);
    }
}
