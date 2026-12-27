namespace Voidforge.Render;

public static class Shaders
{
    public const string FullscreenVert = @"#version 450 core
out vec2 vUv;
void main() {
    vec2 pos = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    vUv = pos;
    gl_Position = vec4(pos * 2.0 - 1.0, 0.0, 1.0);
}";

    // 4K Volumetric Deep-Space Skybox: 3D FBM Nebula + Galactic Dust Band + Multi-Tier Stars + Sun Corona + Anamorphic Flare
    public const string SkyboxFrag = @"#version 450 core
in vec2 vUv;
out vec4 FragColor;

uniform mat4 uInvViewProj;
uniform vec3 uNebulaColor;
uniform vec3 uSunDir;
uniform vec3 uWarpDir;
uniform float uTime;
uniform float uWarpFactor;

float hash31(vec3 p) {
    p = fract(p * vec3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return fract((p.x + p.y) * p.z);
}

float noise3(vec3 x) {
    vec3 i = floor(x);
    vec3 f = fract(x);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(mix(hash31(i + vec3(0,0,0)), hash31(i + vec3(1,0,0)), f.x),
            mix(hash31(i + vec3(0,1,0)), hash31(i + vec3(1,1,0)), f.x), f.y),
        mix(mix(hash31(i + vec3(0,0,1)), hash31(i + vec3(1,0,1)), f.x),
            mix(hash31(i + vec3(0,1,1)), hash31(i + vec3(1,1,1)), f.x), f.y),
        f.z);
}

float fbm(vec3 p) {
    float v = 0.0;
    float a = 0.5;
    for (int i = 0; i < 6; i++) {
        v += a * noise3(p);
        p = p * 2.03 + vec3(13.7, -7.3, 5.1);
        a *= 0.5;
    }
    return v;
}

vec3 starLayer(vec3 d, float scale, float threshold, float brightness) {
    vec3 cell = floor(d * scale);
    vec3 f = fract(d * scale) - 0.5;
    float h = hash31(cell);
    if (h < threshold) return vec3(0.0);
    vec3 offset = vec3(hash31(cell + 11.3), hash31(cell + 27.1), hash31(cell + 53.7)) - 0.5;
    float dist = length(f - offset * 0.65);
    float core = smoothstep(0.16, 0.0, dist);
    float tint = hash31(cell + 91.7);
    vec3 col = mix(vec3(0.68, 0.84, 1.0), vec3(1.0, 0.82, 0.60), tint);
    float twinkle = 0.86 + 0.14 * sin(uTime * (2.0 + tint * 4.0) + h * 60.0);
    return col * core * core * brightness * twinkle;
}

void main() {
    vec4 ndc = vec4(vUv * 2.0 - 1.0, 1.0, 1.0);
    vec4 world = uInvViewProj * ndc;
    vec3 dir = normalize(world.xyz / world.w);

    vec3 col = vec3(0.001, 0.0015, 0.003);

    // Ominous dark Milky Way dust band + subtle deep-space nebulae
    float galPlane = exp(-abs(dir.y * 0.80 + dir.x * 0.36 - dir.z * 0.24) * 5.6);
    float n1 = fbm(dir * 2.3 + vec3(0.0, uTime * 0.003, 0.0));
    float n2 = fbm(dir * 5.1 - vec3(uTime * 0.002, 0.0, 0.0));
    float darkLane = smoothstep(0.36, 0.68, fbm(dir * 3.8 + vec3(4.1, 1.9, -2.3)));
    float dust = smoothstep(0.42, 0.86, n1 * 0.65 + n2 * 0.35);

    vec3 nebA = uNebulaColor * 0.52;
    vec3 nebB = vec3(uNebulaColor.b * 0.32, uNebulaColor.r * 0.18 + 0.015, uNebulaColor.g * 0.38 + 0.03);
    float cloudBody = smoothstep(0.34, 0.78, n1 * 0.62 + n2 * 0.38);
    float filamentNoise = noise3(dir * 11.0 + vec3(n2 * 2.0, 0.0, n1 * 1.7));
    float filaments = pow(smoothstep(0.48, 0.82, filamentNoise), 2.0);
    float cavity = smoothstep(0.40, 0.72, noise3(dir * 4.6 + vec3(8.3, -3.1, 2.4)));
    vec3 coolCloud = mix(nebB, nebA, n2);
    vec3 warmCloud = vec3(0.42, 0.16, 0.30) * (0.35 + n1 * 0.65);
    vec3 cloudColor = mix(coolCloud, warmCloud, smoothstep(0.58, 0.88, n2) * 0.48);
    col += cloudColor * cloudBody * (0.06 + galPlane * 0.48) * (1.0 - darkLane * 0.82);
    col += uNebulaColor * filaments * cloudBody * 0.16;
    col *= 1.0 - cavity * galPlane * 0.10;
    col += uNebulaColor * pow(max(0.0, n1 - 0.56), 2.4) * 0.55;

    // 4-tier crisp pinprick starfield in pitch-black void
    col += starLayer(dir, 135.0, 0.988, 1.55);
    col += starLayer(dir, 235.0, 0.991, 0.95);
    col += starLayer(dir, 370.0, 0.994, 0.52);
    col += starLayer(dir, 540.0, 0.996, 0.30);

    // Distant Star / Sun + Tight Corona + Subtle Anamorphic Streak
    vec3 sunD = normalize(uSunDir);
    float sDot = max(dot(dir, sunD), 0.0);
    float sunCore = smoothstep(0.9988, 0.9997, sDot);
    float coronaNoise = 0.85 + 0.15 * fbm(dir * 18.0 + uTime * 0.25);
    float sunHalo = pow(sDot, 84.0) * 1.10 * coronaNoise + pow(sDot, 16.0) * 0.07;
    vec3 sunCol = mix(vec3(1.0, 0.46, 0.14), vec3(1.0, 0.94, 0.84), pow(sDot, 14.0));
    col += sunCol * (sunCore * 6.0 + sunHalo);

    // Subtle animated solar shafts in the surrounding nebular haze.
    // Angular streaks are modulated by layered noise so they read as broken light,
    // not a uniform starburst or a flat radial-gradient overlay.
    vec3 rayRight = normalize(cross(vec3(0.0, 1.0, 0.0), sunD));
    vec3 rayUp = normalize(cross(sunD, rayRight));
    float rayAngle = atan(dot(dir, rayUp), dot(dir, rayRight));
    float rayNoise = fbm(dir * 34.0 + vec3(0.0, uTime * 0.035, 0.0));
    float rayBands = pow(max(0.0, 0.5 + 0.5 * sin(rayAngle * 24.0 + rayNoise * 4.0)), 3.2);
    float rayEnvelope = pow(sDot, 2.2) * (1.0 - smoothstep(0.88, 0.995, sDot));
    float rayFlicker = 0.88 + 0.12 * sin(uTime * 0.7 + rayAngle * 4.0);
    col += vec3(1.0, 0.43, 0.16) * rayBands * rayEnvelope * rayFlicker * 1.35;

    vec3 rightAxis = rayRight;
    float hAlign = abs(dot(dir, rightAxis));
    float vAlign = abs(dot(dir, normalize(cross(sunD, rightAxis))));
    float flare = exp(-vAlign * 140.0) * exp(-hAlign * 6.5) * smoothstep(0.65, 0.99, sDot);
    col += vec3(1.0, 0.58, 0.22) * flare * 0.55;

    // Massive distant shooting star / bolide streaking across the deep-space skybox every ~16s
    {
        float cycleLen = 16.0;
        float streakDur = 2.6;
        float cycleIdx = floor(uTime / cycleLen);
        float localT = mod(uTime, cycleLen);
        if (localT < streakDur) {
            float prog = localT / streakDur;
            float fade = smoothstep(0.0, 0.14, prog) * (1.0 - smoothstep(0.72, 1.0, prog));
            float az = hash31(vec3(cycleIdx, 1.7, 3.3)) * 6.28318;
            float elev = 0.26 + hash31(vec3(cycleIdx, 5.1, 2.9)) * 0.42;
            vec3 startDir = normalize(vec3(cos(az) * cos(elev), sin(elev), sin(az) * cos(elev)));
            vec3 tangent = normalize(cross(vec3(0.0, 1.0, 0.0), startDir) + vec3(0.0, -0.32, 0.0));
            vec3 headDir = normalize(startDir + tangent * ((prog - 0.5) * 1.15));
            vec3 tailDir = normalize(startDir + tangent * ((prog - 0.5) * 1.15 - 0.22));
            // Closest point on the shooting star arc segment to view ray 'dir'
            vec3 seg = headDir - tailDir;
            float segLenSq = max(dot(seg, seg), 0.0001);
            float u = clamp(dot(dir - tailDir, seg) / segLenSq, 0.0, 1.0);
            vec3 closest = normalize(tailDir + seg * u);
            float angDist = length(dir - closest);
            float headGlow = exp(-length(dir - headDir) * 140.0) * 4.5 + exp(-length(dir - headDir) * 32.0) * 0.95;
            float tailWidth = mix(0.0032, 0.0105, u);
            float tailGlow = exp(-angDist / tailWidth) * pow(u, 1.85) * 2.2;
            vec3 starCol = mix(vec3(0.32, 0.78, 1.0), vec3(1.0, 0.96, 0.85), u);
            col += starCol * (headGlow + tailGlow) * fade;
        }
    }

    if (uWarpFactor > 0.01) {
        vec3 wFwd = normalize(uWarpDir);
        vec3 upRef = abs(wFwd.y) < 0.95 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
        vec3 wRight = normalize(cross(upRef, wFwd));
        vec3 wUp = cross(wFwd, wRight);
        float dFwd = dot(dir, wFwd);
        float dRight = dot(dir, wRight);
        float dUp = dot(dir, wUp);
        float tunnel = pow(clamp(1.0 - abs(dFwd), 0.0, 1.0), 2.4);
        float ang = (abs(dUp) + abs(dRight) > 0.0001) ? atan(dUp, dRight) : 0.0;
        float streak = fbm(vec3(ang * 7.0, dFwd * 2.0 + uTime * 11.0, 1.0));
        col += vec3(0.24, 0.70, 1.0) * tunnel * streak * uWarpFactor * 2.6;
    }

    FragColor = vec4(col, 1.0);
}";

    public const string ShadowVert = @"#version 450 core
layout(location = 0) in vec3 aPos;
uniform mat4 uModel;
uniform mat4 uLightViewProj;
void main() {
    gl_Position = uLightViewProj * uModel * vec4(aPos, 1.0);
}";

    public const string ShadowFrag = @"#version 450 core
void main() { }";

    public const string PbrVert = @"#version 450 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aUv;
layout(location = 3) in float aMatId;

uniform mat4 uModel;
uniform mat4 uViewProj;
uniform mat4 uLightViewProj;

out vec3 vWorldPos;
out vec3 vNormal;
out vec3 vLocalPos;
out vec2 vUv;
out float vMatId;
out vec4 vLightSpacePos;

void main() {
    vec4 wp = uModel * vec4(aPos, 1.0);
    vWorldPos = wp.xyz;
    vNormal = normalize(mat3(transpose(inverse(uModel))) * aNormal);
    vLocalPos = aPos;
    vUv = aUv;
    vMatId = aMatId;
    vLightSpacePos = uLightViewProj * wp;
    gl_Position = uViewProj * wp;
}";

    // Full PBR Cook-Torrance Shader with Tri-Planar 1024x1024 Normal/RMA/Emissive Maps + 8 Dynamic Point Lights!
    public const string PbrFrag = @"#version 450 core
in vec3 vWorldPos;
in vec3 vNormal;
in vec3 vLocalPos;
in vec2 vUv;
in float vMatId;
in vec4 vLightSpacePos;

out vec4 FragColor;

uniform vec3 uCamPos;
uniform vec3 uSunDir;
uniform vec3 uNebulaColor;
uniform vec3 uBaseColor;
uniform vec3 uAccentColor;
uniform float uMetallic;
uniform float uRoughness;
uniform float uIsAsteroid;
uniform float uHitFlash;
uniform float uCloakAlpha;
uniform float uTime;
uniform vec4 uShadowSpheres[32];
uniform int uShadowCount;
uniform sampler2D uShadowMap;
uniform int uShadowMapEnabled;

uniform sampler2D uAlbedoTex;
uniform sampler2D uNormalTex;
uniform sampler2D uRmaTex;
uniform sampler2D uEmissiveTex;

uniform int uLightCount;
uniform vec4 uLightPosRadius[8];
uniform vec4 uLightColorIntensity[8];

const float PI = 3.14159265;

float DistributionGGX(vec3 N, vec3 H, float roughness) {
    float a = roughness * roughness;
    float a2 = a * a;
    float NdotH = max(dot(N, H), 0.0);
    float denom = (NdotH * NdotH * (a2 - 1.0) + 1.0);
    return a2 / max(PI * denom * denom, 0.0001);
}

float GeometrySchlickGGX(float NdotV, float roughness) {
    float r = roughness + 1.0;
    float k = (r * r) / 8.0;
    return NdotV / max(NdotV * (1.0 - k) + k, 0.0001);
}

float GeometrySmith(vec3 N, vec3 V, vec3 L, float roughness) {
    return GeometrySchlickGGX(max(dot(N, V), 0.0), roughness) *
           GeometrySchlickGGX(max(dot(N, L), 0.0), roughness);
}

vec3 FresnelSchlick(float cosTheta, vec3 F0) {
    return F0 + (1.0 - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
}

vec3 FresnelSchlickRoughness(float cosTheta, vec3 F0, float roughness) {
    return F0 + (max(vec3(1.0 - roughness), F0) - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
}

// Roughness-aware procedural deep-space IBL matching the system's galactic band, nebula, and star corona.
vec3 sampleSpaceIBL(vec3 R, vec3 Lsun, vec3 nebulaCol, float roughness) {
    float bandSharpness = mix(5.2, 1.3, roughness);
    float galPlane = exp(-abs(R.y * 0.80 + R.x * 0.36 - R.z * 0.24) * bandSharpness);
    vec3 coolNeb = vec3(nebulaCol.b * 0.34, nebulaCol.r * 0.20 + 0.018, nebulaCol.g * 0.42 + 0.035);
    vec3 nebEnv = mix(coolNeb, nebulaCol * 0.72, 0.45 + 0.55 * galPlane);
    vec3 env = mix(vec3(0.012, 0.016, 0.026), nebEnv * (0.38 + 0.85 * galPlane), 0.78);

    // Sun specular reflection lobe + warm corona
    float sDot = max(dot(R, Lsun), 0.0);
    float sunExp = mix(110.0, 5.0, roughness * roughness);
    float sunSpec = pow(sDot, sunExp) * mix(2.6, 0.28, roughness);
    float corona = pow(sDot, mix(14.0, 3.0, roughness)) * 0.24;
    env += mix(vec3(1.0, 0.56, 0.24), vec3(1.0, 0.94, 0.84), pow(sDot, 8.0)) * (sunSpec + corona);

    // Subtle starfield glints on smooth metallic hulls
    if (roughness < 0.42) {
        vec3 cell = floor(R * 64.0);
        float h = fract(sin(dot(cell, vec3(12.9898, 78.233, 37.719))) * 43758.5453);
        float glint = smoothstep(0.965, 0.998, h) * (1.0 - roughness / 0.42);
        env += mix(vec3(0.72, 0.86, 1.0), vec3(1.0, 0.86, 0.68), fract(h * 19.3)) * glint * 1.15;
    }
    return env;
}

// Low-cost deterministic 3D value noise for layered mineral strata and surface breakup.
float rockHash(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.yxz + 33.33);
    return fract((p.x + p.y) * p.z);
}
float rockNoise(vec3 p) {
    vec3 i = floor(p);
    vec3 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = mix(rockHash(i), rockHash(i + vec3(1,0,0)), f.x);
    float b = mix(rockHash(i + vec3(0,1,0)), rockHash(i + vec3(1,1,0)), f.x);
    float c = mix(rockHash(i + vec3(0,0,1)), rockHash(i + vec3(1,0,1)), f.x);
    float d = mix(rockHash(i + vec3(0,1,1)), rockHash(i + vec3(1,1,1)), f.x);
    return mix(mix(a,b,f.y), mix(c,d,f.y), f.z);
}

// Tri-planar sampling so procedural 3D meshes never have UV stretching!
vec3 sampleTriPlanar(sampler2D tex, vec3 p, vec3 blend, float scale) {
    vec3 cx = texture(tex, p.zy * scale).rgb;
    vec3 cy = texture(tex, p.xz * scale).rgb;
    vec3 cz = texture(tex, p.xy * scale).rgb;
    return cx * blend.x + cy * blend.y + cz * blend.z;
}

float sunVisibility(vec3 worldPos, vec3 L) {
    float visibility = 1.0;
    for (int i = 0; i < uShadowCount; ++i) {
        vec3 toCenter = uShadowSpheres[i].xyz - worldPos;
        float centerDist = length(toCenter);
        float radius = uShadowSpheres[i].w;
        if (centerDist <= radius * 1.06) continue;
        float alongRay = dot(toCenter, L);
        if (alongRay <= 0.0) continue;
        float perpendicularSq = max(dot(toCenter, toCenter) - alongRay * alongRay, 0.0);
        float r2 = radius * radius;
        float edge = max(radius * 0.10, 0.025);
        float occlusion = 1.0 - smoothstep(r2 - edge * radius, r2 + edge * radius, perpendicularSq);
        visibility = min(visibility, 1.0 - occlusion * 0.98);
        if (visibility < 0.02) break;
    }
    return visibility;
}

float sampleShadowMap(vec4 lightSpacePos, vec3 N, vec3 L) {
    if (uShadowMapEnabled == 0) return 1.0;
    vec3 proj = lightSpacePos.xyz / max(lightSpacePos.w, 0.0001);
    proj = proj * 0.5 + 0.5;
    if (proj.z > 1.0 || proj.x < 0.01 || proj.x > 0.99 || proj.y < 0.01 || proj.y > 0.99)
        return 1.0;
    float bias = max(0.0028 * (1.0 - max(dot(N, L), 0.0)), 0.0008);
    vec2 texel = 1.0 / vec2(textureSize(uShadowMap, 0));
    float shadow = 0.0;
    for (int x = -1; x <= 1; ++x) {
        for (int y = -1; y <= 1; ++y) {
            float pcfDepth = texture(uShadowMap, proj.xy + vec2(x, y) * texel * 1.35).r;
            shadow += (proj.z - bias > pcfDepth) ? 1.0 : 0.0;
        }
    }
    shadow /= 9.0;
    // Soft fade near the edges of the orthographic shadow frustum
    float edgeFade = smoothstep(0.01, 0.08, proj.x) * smoothstep(0.99, 0.92, proj.x)
                   * smoothstep(0.01, 0.08, proj.y) * smoothstep(0.99, 0.92, proj.y);
    return 1.0 - shadow * edgeFade * 0.88;
}

vec3 evalPbrLight(vec3 N, vec3 V, vec3 L, vec3 radiance, vec3 albedo, float metallic, float roughness) {
    vec3 H = normalize(V + L);
    vec3 F0 = mix(vec3(0.04), albedo, metallic);
    float NDF = DistributionGGX(N, H, roughness);
    float G = GeometrySmith(N, V, L, roughness);
    vec3 F = FresnelSchlick(max(dot(H, V), 0.0), F0);
    vec3 kD = (vec3(1.0) - F) * (1.0 - metallic);
    float NdotL = max(dot(N, L), 0.0);
    vec3 spec = (NDF * G * F) / max(4.0 * max(dot(N, V), 0.0) * NdotL, 0.001);
    return (kD * albedo / PI + spec) * radiance * NdotL;
}

void main() {
    vec3 Ngeom = normalize(vNormal);
    vec3 blend = abs(Ngeom);
    blend = pow(blend, vec3(4.0));
    blend /= max(blend.x + blend.y + blend.z, 0.0001);

    float uvScale = uIsAsteroid > 0.5 ? 0.55 : 0.42;
    vec3 texAlbedo = sampleTriPlanar(uAlbedoTex, vLocalPos, blend, uvScale);
    vec3 texRma    = sampleTriPlanar(uRmaTex, vLocalPos, blend, uvScale);
    vec3 texNorm   = sampleTriPlanar(uNormalTex, vLocalPos, blend, uvScale) * 2.0 - 1.0;

    // Perturb geometric normal with tri-planar normal map for razor-sharp armor seams & rock cracks
    vec3 upVec = abs(Ngeom.y) < 0.95 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
    vec3 T = normalize(cross(upVec, Ngeom));
    vec3 B = cross(Ngeom, T);
    float bumpStrength = uIsAsteroid > 0.5 ? 0.75 : 0.48;
    vec3 N = normalize(Ngeom + (T * texNorm.x + B * texNorm.y) * bumpStrength);

    vec3 V = normalize(uCamPos - vWorldPos);
    vec3 Lsun = normalize(uSunDir);

    vec3 albedo = uBaseColor * texAlbedo;
    float roughness = clamp(mix(uRoughness, texRma.r, 0.72), 0.08, 0.96);
    float metallic  = clamp(mix(uMetallic, texRma.g, 0.55), 0.0, 0.98);
    float ao        = clamp(texRma.b, 0.25, 1.0);
    vec3 emissive   = vec3(0.0);

    if (uIsAsteroid > 0.5) {
        // Layered basalt, weathered mineral patches and fine geological pitting.
        vec3 rockP = vLocalPos * 3.1;
        float strata = rockNoise(rockP * 0.72 + vec3(0.0, rockP.y * 0.16, 0.0));
        float fracture = rockNoise(rockP * 2.8 + vec3(7.2, 1.4, 3.8));
        float pores = rockNoise(rockP * 10.5);
        float fleck = rockNoise(rockP * 24.0);
        float sediment = smoothstep(0.34, 0.76, strata * 0.68 + fracture * 0.32);
        vec3 basalt = mix(vec3(0.16, 0.17, 0.19), vec3(0.34, 0.31, 0.27), sediment);
        basalt *= 0.82 + fracture * 0.28;
        basalt *= 0.88 + pores * 0.18;
        albedo = mix(albedo * 0.48, basalt, 0.70) * (0.82 + fleck * 0.12);
        float cavity = smoothstep(0.34, 0.72, 1.0 - fracture * 0.72 - pores * 0.28);
        albedo *= 1.0 - cavity * 0.22;
        roughness = clamp(0.72 + (pores - 0.5) * 0.22, 0.48, 0.94);
        metallic = 0.10 + smoothstep(0.72, 0.94, fleck) * 0.24;
        ao *= 0.62 + fracture * 0.24;
        float seamField = rockNoise(rockP * 1.45 + vec3(13.1, 4.7, 9.2));
        float seam = smoothstep(0.76, 0.91, seamField) * smoothstep(0.38, 0.68, fracture);
        float vein = max(max(texRma.g, seam * 0.82), vMatId > 3.5 ? 0.85 : 0.0);
        if (vein > 0.12) {
            float mineralVariation = 0.72 + 0.28 * rockNoise(rockP * 5.4);
            albedo = mix(albedo, uAccentColor * mineralVariation, vein * 0.72);
            metallic = mix(metallic, 0.78, vein);
            roughness = mix(roughness, 0.24, vein);
            float pulse = 1.25 + 0.35 * sin(uTime * 2.4 + vLocalPos.x * 3.0 + vLocalPos.z * 2.0);
            emissive = uAccentColor * vein * pulse * 0.48;
        }
    } else {
        vec3 texEm = sampleTriPlanar(uEmissiveTex, vLocalPos, blend, uvScale);
        if (vMatId < 0.5) {
            // Layered manufactured hull plating: panel breaks, recessed seams,
            // subtle coating variation, and worn metal catching direct light.
            vec3 panelP = vLocalPos * 15.0;
            vec3 panelCell = fract(panelP);
            vec3 panelEdge = min(panelCell, 1.0 - panelCell);
            float seamX = 1.0 - smoothstep(0.018, 0.052, min(panelEdge.y, panelEdge.z));
            float seamY = 1.0 - smoothstep(0.018, 0.052, min(panelEdge.x, panelEdge.z));
            float seamZ = 1.0 - smoothstep(0.018, 0.052, min(panelEdge.x, panelEdge.y));
            float panelSeam = max(max(seamX, seamY), seamZ);
            float panelNoise = rockNoise(vLocalPos * 38.0 + vec3(4.2, 8.1, 2.7));
            float panelWear = rockNoise(vLocalPos * 73.0 + vec3(12.4, 3.6, 7.1));
            float panelVariation = 0.94 + panelNoise * 0.12;
            float edgeWear = smoothstep(0.42, 0.78, panelWear) * (1.0 - panelSeam);
            albedo *= panelVariation;
            albedo *= 1.0 - panelSeam * 0.38;
            albedo = mix(albedo, albedo * 1.22 + vec3(0.035), edgeWear * 0.18);
            roughness = clamp(roughness + panelSeam * 0.16 + (panelNoise - 0.5) * 0.08, 0.08, 0.98);
            metallic = clamp(metallic + edgeWear * 0.08, 0.0, 0.98);
            // Subtle illuminated hull viewports from emissive atlas
            emissive += texEm * 1.15;
        } else if (vMatId > 0.5 && vMatId < 1.5) {
            // Dark structural armor trim
            albedo *= 0.44;
            metallic = min(0.96, metallic + 0.12);
        } else if (vMatId > 1.5 && vMatId < 2.5) {
            // Glowing cockpit canopies, nav strobes & accents
            albedo = uAccentColor;
            roughness = 0.12;
            emissive = uAccentColor * 2.65;
        } else if (vMatId > 2.5 && vMatId < 3.5) {
            // Engine thruster exhaust core
            albedo = vec3(1.0, 0.88, 0.65);
            emissive = mix(uAccentColor, vec3(1.0, 0.94, 0.82), 0.55) * 5.2;
        }
    }

    // 1. Harsh Direct Starlight from the system Sun (high contrast against deep-space shadow)
    vec3 starRad = uIsAsteroid > 0.5 ? vec3(3.15, 2.70, 2.25) : vec3(2.35, 1.98, 1.68);
    float directSunVisibility = min(sunVisibility(vWorldPos, Lsun), sampleShadowMap(vLightSpacePos, Ngeom, Lsun));
    vec3 Lo = evalPbrLight(N, V, Lsun, starRad * directSunVisibility, albedo, metallic, roughness);

    // 2. Dynamic Point Lights (explosions, mining beams, engine glow!)
    for (int i = 0; i < uLightCount; i++) {
        vec3 lPos = uLightPosRadius[i].xyz;
        float lRad = uLightPosRadius[i].w;
        vec3 toL = lPos - vWorldPos;
        float d = length(toL);
        if (d < lRad) {
            float atten = clamp(1.0 - d / lRad, 0.0, 1.0);
            atten = atten * atten;
            vec3 rad = uLightColorIntensity[i].rgb * uLightColorIntensity[i].w * atten;
            Lo += evalPbrLight(N, V, toL / max(d, 0.001), rad, albedo, metallic, roughness);
        }
    }

    // 3. Physically Based Deep-Space IBL (Split-Sum Fresnel Specular + Irradiance Hemisphere)
    vec3 R = reflect(-V, N);
    float NdotV = max(dot(N, V), 0.0);
    vec3 F0 = mix(vec3(0.04), albedo, metallic);
    vec3 F_ibl = FresnelSchlickRoughness(NdotV, F0, roughness);
    vec3 kD_ibl = (vec3(1.0) - F_ibl) * (1.0 - metallic);

    vec3 envSpecCol = sampleSpaceIBL(R, Lsun, uNebulaColor, roughness);
    // Analytic split-sum BRDF scale/bias approximation (energy-conserving metallic reflections)
    float brdfScale = 1.0 - roughness * 0.58;
    float sunSide = smoothstep(-0.18, 0.28, dot(Ngeom, Lsun)) * directSunVisibility;
    float asteroidDarkFactor = uIsAsteroid > 0.5 ? mix(0.28, 1.0, sunSide) : 1.0;

    vec3 hemi = mix(uNebulaColor * 0.025 + vec3(0.008, 0.011, 0.018), uNebulaColor * 0.11 + vec3(0.018, 0.022, 0.032), N.y * 0.5 + 0.5);
    vec3 diffuseIBL = kD_ibl * albedo * hemi * 0.42;
    vec3 specIBL = F_ibl * envSpecCol * brdfScale * (uIsAsteroid > 0.5 ? 0.32 * asteroidDarkFactor : 0.72);
    vec3 ambient = (diffuseIBL + specIBL) * ao;
    if (uIsAsteroid > 0.5) {
        // Subtle dimmed artificial/nebula bounce on the shadowed side so dark rocks remain barely legible
        ambient += albedo * (uNebulaColor * 0.032 + vec3(0.018, 0.022, 0.028)) * ao;
        emissive *= mix(0.32, 1.0, sunSide);
    }
    float rim = pow(clamp(1.0 - NdotV, 0.0, 1.0), 4.2);
    vec3 rimCol = mix(uNebulaColor * 0.78, vec3(0.95, 0.52, 0.18), 0.25) * rim * (uIsAsteroid > 0.5 ? mix(0.07, 0.24, sunSide) : 0.26);

    vec3 color = ambient + Lo + rimCol + emissive;
    color += vec3(1.8, 0.58, 0.20) * uHitFlash;

    float alpha = 1.0;
    if (uCloakAlpha < 0.99) {
        float scan = 0.6 + 0.4 * sin(vWorldPos.y * 12.0 + uTime * 8.0);
        color = mix(color, vec3(0.25, 0.78, 1.0) * 1.8 * scan, 0.55);
        alpha = uCloakAlpha;
    }

    FragColor = vec4(color, alpha);
}";

    // Planet Shader with 1024x512 Equirectangular Storm Texture + Cloud Normal Map + Atmospheric Scattering
    public const string PlanetFrag = @"#version 450 core
in vec3 vWorldPos;
in vec3 vNormal;
in vec3 vLocalPos;
in vec2 vUv;
in float vMatId;

out vec4 FragColor;

uniform vec3 uCamPos;
uniform vec3 uSunDir;
uniform vec3 uNebulaColor;
uniform float uTime;
uniform sampler2D uAlbedoTex;
uniform sampler2D uNormalTex;

float cloudHash(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.yzx + 31.32);
    return fract((p.x + p.y) * p.z);
}
float cloudNoise(vec3 p) {
    vec3 i = floor(p);
    vec3 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = cloudHash(i);
    float b = cloudHash(i + vec3(1.0, 0.0, 0.0));
    float c = cloudHash(i + vec3(0.0, 1.0, 0.0));
    float d = cloudHash(i + vec3(1.0, 1.0, 0.0));
    float e = cloudHash(i + vec3(0.0, 0.0, 1.0));
    float f1 = cloudHash(i + vec3(1.0, 0.0, 1.0));
    float g = cloudHash(i + vec3(0.0, 1.0, 1.0));
    float h = cloudHash(i + vec3(1.0, 1.0, 1.0));
    return mix(mix(mix(a,b,f.x), mix(c,d,f.x), f.y),
               mix(mix(e,f1,f.x), mix(g,h,f.x), f.y), f.z);
}

void main() {
    vec3 N = normalize(vNormal);
    vec3 V = normalize(uCamPos - vWorldPos);
    vec3 L = normalize(uSunDir);
    vec3 localDir = normalize(vLocalPos);

    vec2 uv = vec2(vUv.x + uTime * 0.002, vUv.y);
    vec3 texCol = texture(uAlbedoTex, uv).rgb;
    vec3 texN = texture(uNormalTex, uv).rgb * 2.0 - 1.0;

    vec3 upV = abs(N.y) < 0.95 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
    vec3 T = normalize(cross(upV, N));
    vec3 B = cross(N, T);
    vec3 Np = normalize(N + (T * texN.x + B * texN.y) * 0.35);

    float NdotL = max(dot(Np, L), 0.0);
    float sunFacing = max(dot(N, L), 0.0);
    float wrap = smoothstep(-0.08, 0.82, dot(Np, L));

    // Animated high-altitude cloud banks, broken into natural turbulent cells.
    vec3 cloudP = localDir * 17.0 + vec3(uTime * 0.012, 0.0, -uTime * 0.008);
    float cloudLarge = cloudNoise(cloudP);
    float cloudDetail = cloudNoise(cloudP * 2.7 + vec3(8.3, 2.1, 5.7));
    float cloudField = cloudLarge * 0.72 + cloudDetail * 0.28;
    float cloudCoverage = smoothstep(0.53, 0.72, cloudField);
    float cloudShadow = 1.0 - cloudCoverage * 0.16 * sunFacing;

    vec3 surface = mix(texCol * 0.65, texCol * (uNebulaColor * 0.75 + vec3(0.24)), 0.42);
    vec3 ground = surface * (0.006 + wrap * 1.28) * cloudShadow;
    vec3 cloudTint = mix(vec3(0.54, 0.62, 0.72), vec3(0.96, 0.94, 0.88), 0.42 + 0.38 * sunFacing);
    vec3 clouds = cloudTint * cloudCoverage * (0.035 + 0.82 * sunFacing);

    // Wavelength-biased atmospheric scattering: blue on the day-side limb,
    // warm sunset scattering near the terminator, with a thin outer halo.
    float fresnel = clamp(1.0 - max(dot(N, V), 0.0), 0.0, 1.0);
    float atmosphere = pow(fresnel, 3.1);
    float horizonScatter = pow(fresnel, 7.0);
    float dayAtmosphere = smoothstep(-0.35, 0.72, dot(N, L));
    vec3 skyBlue = vec3(0.12, 0.43, 1.0);
    vec3 sunset = vec3(1.0, 0.34, 0.12);
    vec3 scatterColor = mix(sunset, skyBlue, smoothstep(-0.25, 0.48, dot(N, L)));
    scatterColor = mix(scatterColor, uNebulaColor * 0.55 + skyBlue * 0.45, 0.22);
    vec3 atmo = scatterColor * atmosphere * (0.045 + 0.62 * dayAtmosphere);
    atmo += mix(sunset, skyBlue, dayAtmosphere) * horizonScatter * 0.72;

    vec3 color = ground + clouds + atmo;
    FragColor = vec4(color, 1.0);
}";

    // Planetary Ring Shader with Cassini Gaps & Real Planet Sphere Shadow Casting!
    public const string RingFrag = @"#version 450 core
in vec3 vWorldPos;
in vec3 vNormal;
in vec3 vLocalPos;
in vec2 vUv;
in float vMatId;

out vec4 FragColor;

uniform vec3 uNebulaColor;
uniform vec3 uSunDir;
uniform vec3 uPlanetCenter;
uniform float uPlanetRadius;

void main() {
    float r = vUv.x;
    float bands = 0.52 + 0.48 * sin(r * 52.0) * cos(r * 21.0);
    float cassini = smoothstep(0.025, 0.055, abs(r - 0.62)) * smoothstep(0.012, 0.028, abs(r - 0.34));
    float edgeFade = smoothstep(0.0, 0.08, r) * smoothstep(1.0, 0.88, r);

    // Ray-sphere shadow cast by the gas giant onto its own rings!
    vec3 oc = vWorldPos - uPlanetCenter;
    vec3 L = normalize(uSunDir);
    float b = dot(oc, L);
    float shadow = 1.0;
    if (b < 0.0) {
        float distSq = dot(oc, oc) - b * b;
        float rSq = uPlanetRadius * uPlanetRadius;
        shadow = smoothstep(rSq * 0.94, rSq * 1.06, distSq);
    }

    float alpha = bands * cassini * edgeFade * 0.56;
    vec3 col = mix(vec3(0.46, 0.40, 0.34), uNebulaColor * 0.75 + vec3(0.22), 0.35) * (0.52 + 0.42 * bands);
    col *= (0.015 + 0.985 * shadow);
    FragColor = vec4(col, alpha);
}";

    public const string FxFrag = @"#version 450 core
in vec3 vWorldPos;
in vec3 vNormal;
in vec3 vLocalPos;
in vec2 vUv;
in float vMatId;

out vec4 FragColor;

uniform vec3 uCamPos;
uniform vec4 uFxColor;
uniform float uTime;
uniform float uMode;

void main() {
    vec3 N = normalize(vNormal);
    vec3 V = normalize(uCamPos - vWorldPos);
    float fresnel = pow(clamp(1.0 - abs(dot(N, V)), 0.0, 1.0), 2.4);

    if (uMode < 0.5) {
        // Conformal Ship Power-Grid Micro-Hex Electrical Shield: fine detailed electrical mesh with surging current arcs
        vec3 an = abs(N);
        vec2 uv = (an.y >= an.x && an.y >= an.z) ? vLocalPos.xz * 9.5
                : (an.x >= an.y && an.x >= an.z) ? vLocalPos.zy * 9.5
                : vLocalPos.xy * 9.5;
        vec2 r = vec2(1.0, 1.73205);
        vec2 h = r * 0.5;
        vec2 a = mod(uv, r) - h;
        vec2 b = mod(uv - h, r) - h;
        vec2 gv = dot(a, a) < dot(b, b) ? a : b;
        vec2 ag = abs(gv);
        float d = max(dot(ag, normalize(vec2(1.0, 1.73205))), ag.x);
        float meshLine = smoothstep(0.43, 0.485, d);
        float nodeDot = smoothstep(0.47, 0.496, d);
        float flowWave = pow(0.5 + 0.5 * sin(vLocalPos.z * 6.5 - uTime * 4.2 + vLocalPos.x * 3.1), 5.0);
        float sparkWave = pow(0.5 + 0.5 * sin(vLocalPos.z * 11.0 - uTime * 6.8 + vLocalPos.x * 7.4 + vLocalPos.y * 5.2), 10.0);
        vec3 innerBlue = vec3(0.24, 0.72, 1.00);
        vec3 meshDarkBlue = vec3(0.06, 0.28, 0.82);
        vec3 pulseCyan = vec3(0.82, 0.98, 1.00);
        vec3 col = mix(innerBlue * 0.72, meshDarkBlue, meshLine);
        col = mix(col, pulseCyan, meshLine * flowWave * 0.78 + nodeDot * sparkWave * 0.98);
        col += vec3(0.14, 0.45, 0.85) * fresnel * 0.55;
        FragColor = vec4(col, uFxColor.a * (0.55 + meshLine * 0.45 + fresnel * 0.25));
    } else if (uMode < 1.5) {
        vec2 c = vUv - 0.5;
        float d = length(c) * 2.0;
        float ang = (d > 0.0001) ? atan(c.y, c.x) : 0.0;
        float swirl = sin(ang * 5.0 - uTime * 3.8 + d * 10.0) * 0.5 + 0.5;
        float ripple = sin(d * 18.0 - uTime * 5.0) * 0.5 + 0.5;
        float alpha = smoothstep(1.0, 0.15, d) * (0.45 + 0.45 * swirl);
        vec3 col = mix(uFxColor.rgb, vec3(0.85, 0.95, 1.0), ripple * 0.45) * 2.3;
        FragColor = vec4(col, alpha);
    } else if (uMode < 2.5) {
        float a = uFxColor.a * (0.45 + 0.55 * fresnel);
        FragColor = vec4(uFxColor.rgb * 3.6, a);
    } else if (uMode < 3.5) {
        // Volumetric Beams (Mining lasers, weapon beams, drone beams, safe tether)
        float pulse = 0.82 + 0.18 * sin(vUv.y * 24.0 - uTime * 18.0);
        FragColor = vec4(uFxColor.rgb * 2.8 * pulse, uFxColor.a);
    } else if (uMode < 4.5) {
        // Tactical Ecliptic / Interdiction Perimeter Line Ring
        float pulse = 0.80 + 0.20 * sin(uTime * 3.2 + vLocalPos.x * 2.0);
        FragColor = vec4(uFxColor.rgb * 1.45 * pulse, uFxColor.a);
    } else {
        // Volumetric plasma engine plume (uMode == 5): cubic longitudinal dissolve + soft radial edge falloff
        float axial = smoothstep(0.46, -0.42, vLocalPos.y);
        float tipFade = axial * axial * axial;
        float nozzleFade = smoothstep(-0.50, -0.36, vLocalPos.y);
        float edgeSoft = pow(clamp(abs(dot(N, V)), 0.0, 1.0), 1.45);
        float hotCore = smoothstep(0.10, -0.45, vLocalPos.y);
        float pulse = 0.86 + 0.14 * sin(vLocalPos.y * 22.0 - uTime * 30.0);
        vec3 col = mix(uFxColor.rgb, vec3(0.95, 0.98, 1.0), hotCore * 0.72);
        float alpha = uFxColor.a * tipFade * nozzleFade * edgeSoft * pulse;
        FragColor = vec4(col * (1.8 + hotCore * 1.2) * pulse, alpha);
    }
}";

    public const string DustVert = @"#version 450 core
layout(location = 0) in vec4 aPosSize;
uniform mat4 uViewProj;
uniform vec3 uShipPos;
uniform vec3 uDustOffset;
uniform float uWarpFactor;
out float vAlpha;
void main() {
    vec3 rel = mod(aPosSize.xyz - (uShipPos + uDustOffset) + 70.0, 140.0) - 70.0;
    vec3 wp = uShipPos + rel;
    float d = length(rel);
    vAlpha = smoothstep(68.0, 18.0, d) * (0.38 + uWarpFactor * 0.62);
    gl_Position = uViewProj * vec4(wp, 1.0);
    gl_PointSize = clamp(aPosSize.w * (32.0 / max(gl_Position.w, 1.0)) * (1.0 + uWarpFactor * 2.5), 1.5, 10.0);
}";

    public const string DustFrag = @"#version 450 core
in float vAlpha;
out vec4 FragColor;
uniform float uWarpFactor;
void main() {
    float d = length(gl_PointCoord - 0.5);
    float a = smoothstep(0.5, 0.05, d) * vAlpha;
    vec3 col = mix(vec3(0.75, 0.82, 0.95), vec3(0.45, 0.82, 1.0), uWarpFactor);
    FragColor = vec4(col * 1.4, a);
}";

    // 3D GPU Particle Shader (Sparks, Engine Trails, Explosion Embers)
    public const string ParticleVert = @"#version 450 core
layout(location = 0) in vec4 aPosSize;
layout(location = 1) in vec4 aColorAlpha;
uniform mat4 uViewProj;
out vec4 vCol;
void main() {
    vCol = aColorAlpha;
    gl_Position = uViewProj * vec4(aPosSize.xyz, 1.0);
    gl_PointSize = clamp(aPosSize.w * (95.0 / max(gl_Position.w, 0.5)), 2.0, 48.0);
}";

    public const string ParticleFrag = @"#version 450 core
in vec4 vCol;
out vec4 FragColor;
void main() {
    float d = length(gl_PointCoord - 0.5) * 2.0;
    if (d > 1.0) discard;
    float core = exp(-d * d * 4.5);
    float halo = smoothstep(1.0, 0.0, d) * 0.55;
    vec3 col = mix(vCol.rgb, vec3(1.0, 0.97, 0.90), core * 0.65) * (1.8 + core * 2.4);
    FragColor = vec4(col, (core + halo) * vCol.a);
}";

    public const string BloomExtractFrag = @"#version 450 core
in vec2 vUv;
out vec4 FragColor;
uniform sampler2D uSceneTex;
uniform float uThreshold;
void main() {
    vec3 c = texture(uSceneTex, vUv).rgb;
    if (any(isnan(c)) || any(isinf(c))) c = vec3(0.0);
    c = clamp(c, vec3(0.0), vec3(32.0));
    float luma = dot(c, vec3(0.2126, 0.7152, 0.0722));
    float soft = clamp((luma - uThreshold) / max(luma, 0.0001), 0.0, 1.0);
    FragColor = vec4(c * soft, 1.0);
}";

    public const string BlurFrag = @"#version 450 core
in vec2 vUv;
out vec4 FragColor;
uniform sampler2D uImage;
uniform vec2 uDirection;
void main() {
    const float w[5] = float[](0.227027, 0.1945946, 0.1216216, 0.054054, 0.016216);
    vec2 texel = 1.0 / vec2(textureSize(uImage, 0));
    vec3 res = texture(uImage, vUv).rgb * w[0];
    for (int i = 1; i < 5; i++) {
        vec2 off = uDirection * texel * float(i) * 1.45;
        res += texture(uImage, vUv + off).rgb * w[i];
        res += texture(uImage, vUv - off).rgb * w[i];
    }
    FragColor = vec4(res, 1.0);
}";

    public const string CompositeFrag = @"#version 450 core
in vec2 vUv;
out vec4 FragColor;

uniform sampler2D uSceneTex;
uniform sampler2D uBloomTex;
uniform sampler2D uDepthTex;

uniform int uQuality; // 0=Off, 1=Low, 2=Medium, 3=High, 4=Ultra
uniform float uTime;
uniform float uWarpFactor;
uniform float uEdgeSharpening;
uniform float uNear;
uniform float uFar;
uniform float uFocusDist;

// 1. Bloom
uniform float uBloomIntensity;
// 2. Chromatic Aberration
uniform float uChromaticIntensity;
// 3. Vignette
uniform float uVignetteIntensity;
// 4. Film Grain
uniform float uFilmGrainIntensity;
// 5. Color Grading
uniform float uColorGradingIntensity;
uniform int uColorGradingPreset; // 0=Voidforge, 1=DeepSpace, 2=SolarAmber, 3=NeonSynth, 4=Neutral
// 6. SSAO
uniform float uSsaoIntensity;
// 7. Lens Flare
uniform float uLensFlareIntensity;
// 8. Depth of Field
uniform float uDofIntensity;
// 9. God Rays
uniform float uGodRaysIntensity;
uniform vec2 uSunScreenPos;
uniform float uSunVisible;

float linearizeDepth(float d) {
    float z = d * 2.0 - 1.0;
    return (2.0 * uNear * uFar) / max(uFar + uNear - z * (uFar - uNear), 0.0001);
}

float hash12(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

// VoidForge edge-adaptive spatial sharpening pass.
vec3 edgeAdaptiveSharpen(sampler2D imageTex, vec2 uv, vec3 centerCol, float strength) {
    vec2 texel = 1.0 / vec2(textureSize(imageTex, 0));
    vec3 n = texture(imageTex, uv + vec2(0.0, texel.y)).rgb;
    vec3 s = texture(imageTex, uv - vec2(0.0, texel.y)).rgb;
    vec3 e = texture(imageTex, uv + vec2(texel.x, 0.0)).rgb;
    vec3 w = texture(imageTex, uv - vec2(texel.x, 0.0)).rgb;
    vec3 average = (n + s + e + w) * 0.25;
    vec3 localMin = min(centerCol, min(min(n, s), min(e, w)));
    vec3 localMax = max(centerCol, max(max(n, s), max(e, w)));
    float contrast = max(max(localMax.r - localMin.r, localMax.g - localMin.g), localMax.b - localMin.b);
    float edgeProtection = 1.0 - smoothstep(0.08, 0.42, contrast);
    vec3 sharpened = centerCol + (centerCol - average) * strength * mix(0.45, 1.0, edgeProtection);
    return clamp(sharpened, localMin - 0.035, localMax + 0.035);
}

vec3 ACESFilm(vec3 x) {
    float a = 2.51, b = 0.03, c = 2.43, d = 0.59, e = 0.14;
    return clamp((x * (a * x + b)) / (x * (c * x + d) + e), 0.0, 1.0);
}

vec3 applyColorGrading(vec3 col, int preset, float intensity) {
    float luma = dot(col, vec3(0.2126, 0.7152, 0.0722));
    vec3 graded = col;
    if (preset == 0) {
        // Voidforge Cinematic: cool cobalt shadows, crisp neutral mids, warm amber-orange highlights
        vec3 shadowTint = vec3(0.84, 0.93, 1.12);
        vec3 highlightTint = vec3(1.10, 0.97, 0.86);
        graded *= mix(shadowTint, highlightTint, smoothstep(0.15, 0.85, luma));
        graded = mix(vec3(luma), graded, 1.12);
        graded = pow(max(graded, vec3(0.0)), vec3(1.04));
    } else if (preset == 1) {
        // Deep Space Cold: icy cyan/indigo shadows, crisp steel highlights
        vec3 shadowTint = vec3(0.76, 0.90, 1.18);
        vec3 highlightTint = vec3(0.95, 1.03, 1.10);
        graded *= mix(shadowTint, highlightTint, smoothstep(0.15, 0.85, luma));
        graded = mix(vec3(luma), graded, 1.08);
    } else if (preset == 2) {
        // Solar Amber: warm bronze/gold highlights, deep charcoal shadows
        vec3 shadowTint = vec3(0.96, 0.88, 0.82);
        vec3 highlightTint = vec3(1.18, 1.02, 0.78);
        graded *= mix(shadowTint, highlightTint, smoothstep(0.12, 0.82, luma));
        graded = mix(vec3(luma), graded, 1.14);
    } else if (preset == 3) {
        // Neon Synth: violet-magenta shadow lift, electric cyan highlights
        vec3 shadowTint = vec3(1.06, 0.84, 1.18);
        vec3 highlightTint = vec3(0.86, 1.08, 1.16);
        graded *= mix(shadowTint, highlightTint, smoothstep(0.18, 0.85, luma));
        graded = mix(vec3(luma), graded, 1.22);
    }
    return clamp(mix(col, graded, intensity), 0.0, 1.0);
}

void main() {
    vec2 texel = 1.0 / vec2(textureSize(uSceneTex, 0));
    vec2 center = vUv - 0.5;
    float dist = length(center);
    float rawDepth = texture(uDepthTex, vUv).r;
    float linDepth = linearizeDepth(rawDepth);

    // 1) Base scene sample + Chromatic Aberration (radial + dynamic warp boost)
    vec3 scene;
    float caAmount = uChromaticIntensity * 0.0055 * smoothstep(0.10, 0.75, dist) + uWarpFactor * 0.018;
    if (caAmount > 0.0001) {
        vec2 ca = center * caAmount;
        scene.r = texture(uSceneTex, clamp(vUv + ca, 0.001, 0.999)).r;
        scene.g = texture(uSceneTex, vUv).g;
        scene.b = texture(uSceneTex, clamp(vUv - ca, 0.001, 0.999)).b;
    } else {
        scene = texture(uSceneTex, vUv).rgb;
    }

    // 2) Depth of Field (golden-angle bokeh disc around player ship focus distance)
    if (uDofIntensity > 0.001 && uQuality > 0) {
        float focusDist = max(uFocusDist, 2.0);
        float coc = clamp(abs(linDepth - focusDist) / (focusDist * 2.8 + 18.0), 0.0, 1.0);
        // Keep skybox subtly softened rather than overly smeared
        if (rawDepth > 0.9995) coc *= 0.45;
        float radius = coc * uDofIntensity * 5.5;
        if (radius > 0.35) {
            int taps = (uQuality >= 4) ? 14 : (uQuality == 3 ? 10 : 6);
            vec3 acc = scene;
            float wSum = 1.0;
            float angle = hash12(gl_FragCoord.xy) * 6.28318;
            for (int i = 1; i <= 14; i++) {
                if (i > taps) break;
                float r = sqrt(float(i) / float(taps)) * radius;
                angle += 2.3999632; // golden angle
                vec2 off = vec2(cos(angle), sin(angle)) * texel * r;
                vec2 suv = clamp(vUv + off, 0.001, 0.999);
                acc += texture(uSceneTex, suv).rgb;
                wSum += 1.0;
            }
            scene = acc / wSum;
        }
    }

    // 3) Edge-Adaptive Spatial Sharpening
    if (uEdgeSharpening > 0.001) {
        scene = edgeAdaptiveSharpen(uSceneTex, vUv, scene, clamp(uEdgeSharpening, 0.0, 1.0));
    }

    // 5) Screen-Space Ambient Occlusion (SSAO) + 1-Bounce Screen-Space Global Illumination (SSGI)
    if (uSsaoIntensity > 0.001 && uQuality > 0 && rawDepth < 0.9994) {
        int taps = (uQuality >= 4) ? 16 : (uQuality == 3 ? 12 : (uQuality == 2 ? 8 : 4));
        float occ = 0.0;
        vec3 giBounce = vec3(0.0);
        float giWeight = 0.0;
        float radiusPx = clamp(240.0 / max(linDepth, 4.0), 3.0, 24.0);
        float rot = hash12(gl_FragCoord.xy) * 6.28318;
        float bias = max(0.08, linDepth * 0.015);
        float range = max(2.0, linDepth * 0.14);
        float giRange = max(8.0, linDepth * 0.35);
        for (int i = 0; i < 16; i++) {
            if (i >= taps) break;
            float a = rot + float(i) * (6.28318 / float(taps));
            float rFrac = 0.35 + 0.65 * fract(float(i) * 0.6180339);
            float r = rFrac * radiusPx;
            vec2 suv = clamp(vUv + vec2(cos(a), sin(a)) * texel * r, 0.001, 0.999);
            float sRaw = texture(uDepthTex, suv).r;
            float sDepth = linearizeDepth(sRaw);
            float diff = linDepth - sDepth;
            if (diff > bias && diff < range) {
                occ += smoothstep(range, bias, diff);
            }
            // 1-bounce SSGI: bright nearby engines, beams, and explosions bounce colored light onto adjacent hulls
            if (sRaw < 0.9994 && abs(diff) < giRange) {
                vec3 sCol = texture(uSceneTex, suv).rgb;
                float sLuma = dot(sCol, vec3(0.2126, 0.7152, 0.0722));
                if (sLuma > 0.45) {
                    float w = (1.0 - rFrac * 0.65) * (1.0 - abs(diff) / giRange);
                    giBounce += min(sCol, vec3(4.0)) * w;
                    giWeight += w;
                }
            }
        }
        float ao = 1.0 - clamp((occ / float(taps)) * uSsaoIntensity * 1.45, 0.0, 0.78);
        scene *= ao;
        if (giWeight > 0.001) {
            float giStrength = clamp(uSsaoIntensity * 0.22, 0.0, 0.32);
            scene += (giBounce / float(taps)) * giStrength;
        }
    }

    // 6) HDR Bloom
    vec3 bloom = texture(uBloomTex, vUv).rgb;
    if (any(isnan(scene)) || any(isinf(scene))) scene = vec3(0.0);
    if (any(isnan(bloom)) || any(isinf(bloom))) bloom = vec3(0.0);
    vec3 hdr = max(scene, vec3(0.0)) + max(bloom, vec3(0.0)) * uBloomIntensity;

    // 7) God Rays (Screen-Space Volumetric Light Scattering from Sun)
    if (uGodRaysIntensity > 0.001 && uSunVisible > 0.001 && uQuality > 0) {
        int steps = (uQuality >= 4) ? 40 : (uQuality == 3 ? 28 : (uQuality == 2 ? 20 : 12));
        vec2 delta = (uSunScreenPos - vUv) * (0.92 / float(steps));
        vec2 rayUv = vUv;
        float decay = 0.94;
        float illum = 1.0;
        vec3 shaft = vec3(0.0);
        for (int i = 0; i < 40; i++) {
            if (i >= steps) break;
            rayUv += delta;
            if (rayUv.x < 0.0 || rayUv.x > 1.0 || rayUv.y < 0.0 || rayUv.y > 1.0) break;
            float d = texture(uDepthTex, rayUv).r;
            if (d > 0.999) {
                vec3 sCol = texture(uBloomTex, rayUv).rgb;
                shaft += sCol * illum;
            }
            illum *= decay;
        }
        float sunDist = length(vUv - uSunScreenPos);
        float falloff = exp(-sunDist * 1.35);
        hdr += (shaft / float(steps)) * vec3(1.0, 0.78, 0.52) * uGodRaysIntensity * uSunVisible * falloff * 1.85;
    }

    // 8) Lens Flare (Anamorphic Streak + Chromatic Ghost Reflections)
    if (uLensFlareIntensity > 0.001 && uQuality > 0) {
        vec3 flare = vec3(0.0);
        // Bloom-driven ghost reflections mirrored across screen center
        vec2 ghostVec = (vec2(0.5) - vUv) * 0.42;
        for (int g = 1; g <= 3; g++) {
            vec2 guv = vUv + ghostVec * float(g);
            if (guv.x > 0.0 && guv.x < 1.0 && guv.y > 0.0 && guv.y < 1.0) {
                float w = pow(max(0.0, 1.0 - length(guv - 0.5) * 1.6), 2.5);
                vec3 gs = texture(uBloomTex, guv).rgb;
                vec3 tint = (g == 1) ? vec3(0.45, 0.75, 1.0) : (g == 2 ? vec3(1.0, 0.65, 0.30) : vec3(0.70, 0.55, 1.0));
                flare += gs * tint * w * 0.24;
            }
        }
        // Sun-driven anamorphic horizontal streak & iris halo
        if (uSunVisible > 0.001) {
            vec2 dSun = vUv - uSunScreenPos;
            float hStreak = exp(-abs(dSun.y) * 95.0) * exp(-abs(dSun.x) * 3.8);
            float halo = exp(-abs(length(vUv - (vec2(1.0) - uSunScreenPos)) - 0.16) * 28.0) * 0.35;
            flare += (vec3(1.0, 0.68, 0.32) * hStreak * 0.95 + vec3(0.35, 0.72, 1.0) * halo) * uSunVisible;
        }
        hdr += flare * uLensFlareIntensity;
    }

    // 9) ACES Filmic Tone Mapping + Gamma + Custom Sci-Fi Color Grading
    vec3 mapped = ACESFilm(hdr * 0.84);
    mapped = pow(mapped, vec3(1.0 / 2.2));
    if (uColorGradingIntensity > 0.001 && uColorGradingPreset != 4) {
        mapped = applyColorGrading(mapped, uColorGradingPreset, uColorGradingIntensity);
    }

    // 10) Vignette + Animated Film Grain
    if (uVignetteIntensity > 0.001) {
        float vig = smoothstep(0.95, 0.25, dist);
        mapped *= mix(1.0 - uVignetteIntensity * 0.68, 1.0, vig);
    }

    if (uFilmGrainIntensity > 0.001) {
        float g = hash12(gl_FragCoord.xy + fract(uTime * 17.31) * 400.0) - 0.5;
        float luma = dot(mapped, vec3(0.2126, 0.7152, 0.0722));
        float grainMask = 1.0 - smoothstep(0.65, 1.0, luma) * 0.6;
        mapped += g * uFilmGrainIntensity * 0.085 * grainMask;
    } else {
        // Subtle 1-bit dither to prevent dark-space banding when grain is off
        float dither = hash12(gl_FragCoord.xy) - 0.5;
        mapped += dither / 255.0;
    }

    FragColor = vec4(clamp(mapped, 0.0, 1.0), 1.0);
}";
}
