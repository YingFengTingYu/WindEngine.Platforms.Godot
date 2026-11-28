shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;
uniform vec4 wind_constants[16];
varying vec4 tint;
void vertex() { tint = COLOR; }
void fragment() {
    vec4 texel = texture(TEXTURE, UV);
    COLOR = vec4((texel.a - texel.rgb) * wind_constants[0].rgb + texel.rgb * tint.rgb, texel.a * tint.a);
    // WIND_COMPOSITE
}
