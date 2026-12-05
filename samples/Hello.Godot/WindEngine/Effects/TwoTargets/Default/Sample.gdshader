shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;
uniform int wind_output;
uniform sampler2D DetailTexture : repeat_disable, filter_nearest;
void fragment() {
    COLOR = wind_output == 0 ? texture(TEXTURE, UV) : texture(DetailTexture, UV);
    // WIND_COMPOSITE
}
