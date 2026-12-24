#version 440
layout(location = 0) in vec2 qt_TexCoord0;
layout(location = 0) out vec4 fragColor;
layout(std140, binding = 0) uniform buf {
    mat4 qt_Matrix;
    float qt_Opacity;
    vec4 view;        // largeur, hauteur du quad, origine écran
    vec4 screenSize;
    vec4 tint;        // teinte T, a
    vec4 tone;        // g, s, l, borne de luminance relative (max en sombre, min en clair)
    vec4 lens;        // largeur du biseau, déviation, liseré, ombre
    vec4 flags;       // clair, survol, halo intérieur
    vec4 rimColor;
    vec4 frameBox;
    vec4 frameInfo;   // rayon, actif
    vec4 box0;
    vec4 radii0;
    vec4 slab0;
    vec4 params0;
    vec4 box1;
    vec4 radii1;
    vec4 slab1;
    vec4 params1;
    vec4 box2;
    vec4 radii2;
    vec4 slab2;
    vec4 params2;
    vec4 box3;
    vec4 radii3;
    vec4 slab3;
    vec4 params3;
    vec4 box4;
    vec4 radii4;
    vec4 slab4;
    vec4 params4;
    vec4 box5;
    vec4 radii5;
    vec4 slab5;
    vec4 params5;
};
layout(binding = 1) uniform sampler2D source;

float roundBox(vec2 p, vec4 b, vec4 r) {
    vec2 c = 0.5 * (b.xy + b.zw), h = 0.5 * (b.zw - b.xy);
    vec2 q = p - c;
    float rad = q.x < 0.0 ? (q.y < 0.0 ? r.x : r.w) : (q.y < 0.0 ? r.y : r.z);
    vec2 k = abs(q) - h + rad;
    return min(max(k.x, k.y), 0.0) + length(max(k, 0.0)) - rad;
}

// Union à raccord concave circulaire de rayon r.
float fillet(float a, float b, float r) {
    return max(r, min(a, b)) - length(max(vec2(r) - vec2(a, b), 0.0));
}

float shape(vec2 p, float frame, vec4 box, vec4 radii, vec4 slab, vec4 params) {
    if (params.z < 0.5)
        return 1e5;
    float d = roundBox(p, box, radii);
    if (params.y > 1.5)
        return fillet(d, frame, params.x);
    if (params.y > 0.5)
        return fillet(d, roundBox(p, slab, vec4(0.0)), params.x);
    return d;
}

float zone(float bound, vec2 p, vec4 box, vec4 radii, vec4 params) {
    if (params.z < 0.5)
        return bound;
    return mix(bound, params.w, smoothstep(10.0, -14.0, roundBox(p, box, radii)));
}

float field(vec2 p) {
    float fr = frameInfo.y > 0.5 ? -roundBox(p, frameBox, vec4(frameInfo.x)) : 1e5;
    float d = fr;
    d = min(d, shape(p, fr, box0, radii0, slab0, params0));
    d = min(d, shape(p, fr, box1, radii1, slab1, params1));
    d = min(d, shape(p, fr, box2, radii2, slab2, params2));
    d = min(d, shape(p, fr, box3, radii3, slab3, params3));
    d = min(d, shape(p, fr, box4, radii4, slab4, params4));
    d = min(d, shape(p, fr, box5, radii5, slab5, params5));
    return d;
}

float toLinear(float c) { return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4); }
float toSrgb(float c) { return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(c, 1.0 / 2.4) - 0.055; }

vec3 toOklab(vec3 c) {
    vec3 lms = vec3(dot(c, vec3(0.4122214708, 0.5363325363, 0.0514459929)),
                    dot(c, vec3(0.2119034982, 0.6806995451, 0.1073969566)),
                    dot(c, vec3(0.0883024619, 0.2817188376, 0.6299787005)));
    lms = pow(max(lms, 0.0), vec3(1.0 / 3.0));
    return vec3(dot(lms, vec3(0.2104542553, 0.7936177850, -0.0040720468)),
                dot(lms, vec3(1.9779984951, -2.4285922050, 0.4505937099)),
                dot(lms, vec3(0.0259040371, 0.7827717662, -0.8086757660)));
}

vec3 fromOklab(vec3 c) {
    vec3 lms = vec3(c.x + 0.3963377774 * c.y + 0.2158037573 * c.z,
                    c.x - 0.1055613458 * c.y - 0.0638541728 * c.z,
                    c.x - 0.0894841775 * c.y - 1.2914855480 * c.z);
    lms = lms * lms * lms;
    return vec3(dot(lms, vec3(4.0767416621, -3.3077115913, 0.2309699292)),
                dot(lms, vec3(-1.2684380046, 2.6097574011, -0.3413193965)),
                dot(lms, vec3(-0.0041960863, -0.7034186147, 1.7076147010)));
}

// Luminance y plus chroma d, comprimée en douceur avant les bords du gamut : aucun canal écrêté, teinte gardée.
vec3 soft(float y, vec3 d) {
    vec3 room = max(mix(vec3(y), vec3(1.0 - y), step(0.0, d)), 1e-4);
    vec3 r3 = abs(d) / room;
    float r = max(r3.x, max(r3.y, r3.z));
    if (r > 0.6)
        d *= (0.6 + 0.34 * (1.0 - exp(-(r - 0.6) / 0.34))) / r;
    return y + d;
}

void main() {
    vec2 p = qt_TexCoord0 * view.xy;
    float d = field(p);
    float aa = max(fwidth(d), 0.5);
    float cover = clamp(0.5 - d / aa, 0.0, 1.0);
    float shade = 0.0;
    if (lens.w > 0.0 && d > -1.0)
        shade = lens.w * exp(-max(d, 0.0) / 5.0) * clamp((14.0 - d) / 6.0, 0.0, 1.0);
    if (cover <= 0.0) {
        fragColor = vec4(0.0, 0.0, 0.0, shade) * qt_Opacity;
        return;
    }
    float bezel = max(lens.x, 1.0);
    vec2 n = vec2(0.0);
    float t = 0.0;
    if (lens.x > 0.0 && -d < bezel) {
        vec2 e = vec2(1.0, 0.0);
        vec2 g = vec2(field(p + e.xy) - field(p - e.xy), field(p + e.yx) - field(p - e.yx));
        n = g / max(length(g), 1e-4);
        t = clamp(1.0 + d / bezel, 0.0, 1.0);
    }
    // Lentille : près du bord, l'image est tirée depuis l'intérieur (grossissement qui suit la silhouette).
    vec2 at = (p + view.zw - n * lens.y * t * t) / screenSize.xy;
    vec3 b = texture(source, at).rgb;
    float y = dot(b, vec3(0.2126, 0.7152, 0.0722));
    float base = clamp(tone.x * y + tone.z, 0.0, 1.0);
    vec3 c = soft(base, tone.x * tone.y * (b - vec3(y)));
    // Encre sombre : la teinte se pose en « superposition » (screen), le verre n'est jamais plus sombre que le fond.
    c = flags.w > 0.5 ? c + (1.0 - c) * tint.a * tint.rgb : mix(c, tint.rgb, tint.a);
    // Halo de matière : le bord capte un peu de lumière, plus large que le liseré.
    float inner = max(-d, 0.0);
    c += (1.0 - c) * 1.2 * flags.z * t * t;
    c = mix(c, rimColor.rgb, flags.z * t * t * t);
    c += flags.y * 0.035;
    // Lisibilité : la luminance reste du bon côté de la borne, avec un genou doux qui garde la structure de l'image.
    vec3 lin = vec3(toLinear(clamp(c.r, 0.0, 1.0)), toLinear(clamp(c.g, 0.0, 1.0)), toLinear(clamp(c.b, 0.0, 1.0)));
    float lum = dot(lin, vec3(0.2126, 0.7152, 0.0722));
    float cap = tone.w;
    cap = zone(cap, p, box0, radii0, params0);
    cap = zone(cap, p, box1, radii1, params1);
    cap = zone(cap, p, box2, radii2, params2);
    cap = zone(cap, p, box3, radii3, params3);
    cap = zone(cap, p, box4, radii4, params4);
    cap = zone(cap, p, box5, radii5, params5);
    if (flags.x < 0.5) {
        float knee = cap * 0.72;
        // « profond » (flags.w < 0) : assombrissement proportionnel à la luminance, le dégradé du fond reste lisible.
        bool through = flags.w < -0.5;
        {   // Toujours appliqué : un traitement limité aux pixels hors borne dessinait une cassure au genou.
            float to = through ? cap * lum / (lum + 0.16)
                     : lum > knee ? knee + (cap - knee) * (1.0 - exp(-(lum - knee) / (cap - knee))) : lum;
            float dimmed = clamp(4.0 * (lum - to) / max(lum, 1e-5), 0.0, 1.0);
            lin *= to / max(lum, 1e-5);
            // Couleur chaude assombrie : un peu moins saturée en OKLab, teinte gardée (pas de brun-olive).
            vec3 lab = toOklab(lin);
            float warm = smoothstep(0.0, 0.05, lab.z) * smoothstep(-0.05, 0.02, lab.y);
            lab.yz *= 1.0 - 0.22 * warm * dimmed;
            vec3 dim = fromOklab(lab);
            lin = soft(to, dim - dot(dim, vec3(0.2126, 0.7152, 0.0722)));
        }
    } else {
        float knee = 1.0 - (1.0 - cap) * 0.72;
        {
            float to = lum < knee ? knee - (knee - cap) * (1.0 - exp(-(knee - lum) / (knee - cap))) : lum;
            // Éclaircir en OKLab : la clarté monte, la chroma reste (lait coloré plutôt que beige).
            vec3 lab = toOklab(lin);
            lab.x += pow(to, 1.0 / 3.0) - pow(max(lum, 0.0), 1.0 / 3.0);
            vec3 up = fromOklab(lab);
            lin = soft(to, up - dot(up, vec3(0.2126, 0.7152, 0.0722)));
        }
    }
    c = vec3(toSrgb(lin.r), toSrgb(lin.g), toSrgb(lin.b));
    // Liseré directionnel : lumière venue du haut-gauche, rappel plus faible en bas-droite.
    if (lens.z > 0.0 && inner < bezel) {
        float k = dot(n, normalize(vec2(-0.45, -1.0)));
        float side = 0.16 + 0.84 * pow(max(k, 0.0), 1.5) + 0.45 * pow(max(-k, 0.0), 2.0);
        float line = clamp(2.2 - inner, 0.0, 1.0) + 0.32 * exp(-inner / 5.0);
        c = mix(c, rimColor.rgb, clamp(lens.z * side * line, 0.0, 1.0));
        if (flags.x < 0.5)
            c *= 1.0 - 0.16 * lens.z * smoothstep(2.0, 4.0, inner) * (1.0 - smoothstep(5.0, 9.0, inner));
        else    // fond clair : un trait fin au ras du bord détache la forme sans ternir la matière
            c *= 1.0 - 0.14 * lens.z * clamp(1.2 - inner, 0.0, 1.0);
    }
    c += (fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453) - 0.5) / 255.0;
    c = clamp(c, 0.0, 1.0);
    fragColor = vec4(c * cover, cover + shade * (1.0 - cover)) * qt_Opacity;
}
