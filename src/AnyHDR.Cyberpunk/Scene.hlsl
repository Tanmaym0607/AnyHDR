// Evaluate the game LUT from a linear, exposed Rec.709 scene sample.
// The original composite, bloom, UI and HDR10 output passes stay in the game.
float3 SceneMap(float3 light, float white, float peak)
{
    const float3 weights = float3(.2126, .7152, .0722);
    float y = dot(light, weights);
    if (!(y > 0)) return 0;
    float knee = .75 * white;
    float span = max(peak - knee, 1);
    float over = max(y * white - knee, 0);
    float n = min(y * white, knee) + span * (over / (over + span));
    // Limit chroma towards a neutral of equal luminance only near a boundary.
    float3 d = (light / y - 1) * n;
    float r = max(max(d.x, max(d.y, d.z)) / max(peak - n, .00001),
                  -min(d.x, min(d.y, d.z)) / max(n, .00001));
    float excess = max(r - .9, 0);
    float fit = r > .9 ? (.9 + .1 * excess / (.1 + excess)) / r : 1;
    return (n + fit * d) / white;
}
