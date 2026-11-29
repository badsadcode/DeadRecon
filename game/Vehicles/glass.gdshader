// A jeep's windscreen: nearly clear glass (a faint green tint, sky and sun reflected more at a grazing angle), with
// what the road leaves on it: mud when it's wet, dust when it's dry, thickest at the bottom and the edges. In the
// rain, drops run down the glass and the wipers keep two arcs clear.
// UV: x across (0 left .. 1 right, seen from the driver), y down (0 top .. 1 bottom).
shader_type spatial;
render_mode blend_mix, cull_disabled, depth_draw_opaque, specular_schlick_ggx;

uniform float dirt : hint_range(0.0, 1.0) = 0.0;
uniform vec3 dirt_color : source_color = vec3(0.3, 0.22, 0.13);
uniform float rain : hint_range(0.0, 1.0) = 0.0;
uniform float wiping = 0.0;        // 1 while the wipers run (rain)
uniform float wiper_phase = 0.0;   // 0..1, sweep position

float hash(vec2 p) { vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
float noise(vec2 p) {
	vec2 i = floor(p), f = fract(p); vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), u.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), u.x), u.y);
}

// Inside a wiper's swept arc (pivots at the bottom, a third and two thirds across, sweeping 120 degrees).
float wiped(vec2 uv) {
	float w = 0.0;
	for (int k = 0; k < 2; k++) {
		vec2 pivot = vec2(k == 0 ? 0.28 : 0.72, 1.05);
		vec2 d = (uv - pivot) * vec2(1.0, 0.9);
		float r = length(d);
		float a = atan(d.x, -d.y);              // 0 straight up
		w = max(w, step(0.12, r) * step(r, 0.78) * step(abs(a), 1.05));
	}
	return w;
}

void fragment() {
	vec2 uv = vec2(UV.x, 1.0 - UV.y);   // (the quad's UV runs bottom-up here: mud belongs at the bottom)
	// Dirt: blotchy, more at the bottom and the edges, less where the wipers have been.
	float n = noise(uv * vec2(9.0, 5.0)) * 0.6 + noise(uv * vec2(31.0, 19.0)) * 0.4;
	float where = smoothstep(0.1, 1.0, uv.y) * 0.75 + (1.0 - smoothstep(0.0, 0.12, min(uv.x, 1.0 - uv.x))) * 0.4;
	float cover = smoothstep(1.0 - dirt * 1.3, 1.15 - dirt * 1.3, n * 0.6 + where * 0.7);
	cover *= 1.0 - wiping * wiped(uv) * 0.85;
	// Rain: drops (small, round, running down a little), fresh ones popping in.
	float drops = 0.0;
	if (rain > 0.02) {
		vec2 g = uv * vec2(26.0, 14.0);
		vec2 cell = floor(g);
		float h = hash(cell);
		float life = fract(TIME * (0.3 + h * 0.5) + h * 7.0);
		vec2 c = vec2(hash(cell + 3.1), fract(hash(cell + 7.7) + life * 0.6 * h));
		float d = length((fract(g) - c) * vec2(1.0, 0.7));
		drops = smoothstep(0.22, 0.12, d) * step(h, rain * 0.9) * (1.0 - wiping * wiped(uv) * step(0.3, fract(wiper_phase + uv.x * 0.2)));
	}
	vec3 v = normalize(VIEW);
	float fres = 0.04 + 0.6 * pow(1.0 - abs(dot(NORMAL, v)), 4.0);
	ALBEDO = mix(vec3(0.06, 0.08, 0.07), dirt_color, cover);
	ALPHA = clamp(0.06 + fres + cover * 0.92 + drops * 0.25, 0.0, 1.0);
	ROUGHNESS = mix(0.04, 0.95, cover);
	SPECULAR = mix(0.6, 0.1, cover);
	// Drops bend the light: a little extra glint.
	NORMAL = normalize(NORMAL + vec3(drops * 0.3));
}
