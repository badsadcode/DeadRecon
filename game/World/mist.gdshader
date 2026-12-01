// Mist banks (MistBanks.cs): huge soft cards of drifting noise, lit by the time of day.
// Billboards turn round Y to face you; the flat sheets lie over the valleys for views from above.
// They fade where they meet the ground (scene depth) and as you walk into them, so no card edge ever shows.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;

uniform sampler2D noise_tex : filter_linear_mipmap, repeat_enable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
uniform vec3 tint : source_color = vec3(0.85, 0.88, 0.9);
uniform float amount = 1.0;          // how much mist the hour and weather allow (0..1)
uniform bool billboard = true;
uniform vec2 drift = vec2(0.006, 0.002);

instance uniform float strength = 1.0;   // this card's share: banks come and go as the amount rises and falls
instance uniform float seed = 0.0;

void vertex() {
	if (billboard) {
		MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
			vec4(normalize(cross(vec3(0.0, 1.0, 0.0), INV_VIEW_MATRIX[2].xyz)), 0.0),
			vec4(0.0, 1.0, 0.0, 0.0),
			vec4(normalize(cross(INV_VIEW_MATRIX[0].xyz, vec3(0.0, 1.0, 0.0))), 0.0),
			MODEL_MATRIX[3]);
		MODELVIEW_MATRIX = MODELVIEW_MATRIX * mat4(
			vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0),
			vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0),
			vec4(0.0, 0.0, length(MODEL_MATRIX[2].xyz), 0.0),
			vec4(0.0, 0.0, 0.0, 1.0));
		MODELVIEW_NORMAL_MATRIX = mat3(MODELVIEW_MATRIX);
	}
}

void fragment() {
	vec2 c = UV - 0.5;
	// Soft oval; billboards are flatter at the bottom (mist lies on something) and wispy at the top.
	float shape = billboard
		? smoothstep(0.5, 0.12, length(c * vec2(1.0, 1.0 + 0.6 * step(0.0, c.y)))) * smoothstep(0.5, 0.36, abs(c.y))
		: smoothstep(0.5, 0.18, length(c));
	vec2 p = UV * (billboard ? vec2(1.6, 0.6) : vec2(1.4, 1.4)) + vec2(seed * 0.731, seed * 0.379);
	float n1 = texture(noise_tex, p + drift * TIME).r;
	float n2 = texture(noise_tex, p * 2.3 - drift.yx * TIME * 1.7 + 0.5).r;
	float n = n1 * 0.65 + n2 * 0.35;
	float wisp = smoothstep(0.22, 0.9, n + (shape - 0.5) * 0.45);   // soft: thin veils, no hard white edges

	// Where the card meets the ground or trees: fade over ~14 m (soft particles).
	float depth = texture(depth_tex, SCREEN_UV).x;
	vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
	float scene_z = -view.z / view.w;
	float frag_z = -VERTEX.z;
	float soft = smoothstep(0.0, 1.0, clamp((scene_z - frag_z) / 30.0, 0.0, 1.0));
	// Walking into a bank: it thins out round you (the ground mist particles take over).
	float near = smoothstep(35.0, 110.0, frag_z);

	ALBEDO = tint * mix(0.86, 1.04, n);
	ALPHA = clamp(shape * wisp * soft * near * strength * amount * 0.62, 0.0, 1.0);
}
