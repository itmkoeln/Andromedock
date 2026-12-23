// Rahmen um AMDs FSR 1: erst hochskalieren (EASU), dann nachschärfen (RCAS).
#define A_GPU 1
#define A_HLSL 1
//#include ffx_a.h

cbuffer Constants : register(b0) { uint4 Con0, Con1, Con2, Con3; };
Texture2D<float4> Picture : register(t0);
SamplerState Clamped : register(s0);

#define FSR_EASU_F 1
AF4 FsrEasuRF(AF2 p) { return Picture.GatherRed(Clamped, p); }
AF4 FsrEasuGF(AF2 p) { return Picture.GatherGreen(Clamped, p); }
AF4 FsrEasuBF(AF2 p) { return Picture.GatherBlue(Clamped, p); }
#define FSR_RCAS_F 1
AF4 FsrRcasLoadF(ASU2 p) { return Picture.Load(int3(p, 0)); }
void FsrRcasInputF(inout AF1 r, inout AF1 g, inout AF1 b) {}
//#include ffx_fsr1.h

// Ein Dreieck, das den ganzen Bildschirm bedeckt.
float4 Corner(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1); }

float4 Upscale(float4 at : SV_Position) : SV_Target
{
    AF3 color;
    FsrEasuF(color, AU2(at.xy), Con0, Con1, Con2, Con3);
    return float4(color, 1);
}

float4 Sharpen(float4 at : SV_Position) : SV_Target
{
    AF3 color;
    FsrRcasF(color.r, color.g, color.b, AU2(at.xy), Con0);
    return float4(color, 1);
}
