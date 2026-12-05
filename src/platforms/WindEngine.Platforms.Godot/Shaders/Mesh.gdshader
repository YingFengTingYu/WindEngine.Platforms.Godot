shader_type spatial;
render_mode unshaded, cull_disabled, fog_disabled;
uniform mat4 wind_wvp;
uniform bool wind_instanced = false;
uniform vec4 wind_tint = vec4(1.0);
uniform sampler2D wind_texture : hint_default_white, repeat_enable, filter_linear;
uniform sampler2D wind_bones : repeat_disable, filter_nearest;
uniform bool wind_skinned = false;
uniform float wind_cutoff = 0.0;
uniform float wind_clear_depth = 1.0;
uniform vec4 wind_uv = vec4(0.0,0.0,1.0,1.0);
uniform bool wind_atlas = false;
varying vec4 tint;
varying vec3 emission;
varying float clip_depth;
vec4 skin(vec4 p, int joint) {
    return mat4(texelFetch(wind_bones, ivec2(0,joint),0), texelFetch(wind_bones, ivec2(1,joint),0),
                texelFetch(wind_bones, ivec2(2,joint),0), texelFetch(wind_bones, ivec2(3,joint),0)) * p;
}
void vertex() {
    vec4 p = vec4(VERTEX, 1.0);
    if (wind_skinned)
        p = skin(p,int(CUSTOM0.x))*CUSTOM1.x + skin(p,int(CUSTOM0.y))*CUSTOM1.y +
            skin(p,int(CUSTOM0.z))*CUSTOM1.z + skin(p,int(CUSTOM0.w))*CUSTOM1.w;
    vec4 clip = wind_instanced ? wind_wvp * MODEL_MATRIX * p : wind_wvp * p;
    clip_depth = clip.z / clip.w;
    clip.y = -clip.y;
    clip.z = clip.w + (CLIP_SPACE_FAR - 1.0) * clip.z;
    POSITION = clip;
    bool prepared = wind_tint.a <= -1.0;
    tint = COLOR * vec4(wind_tint.rgb, prepared ? -1.0-wind_tint.a : wind_tint.a);
    emission = prepared ? CUSTOM2.rgb : vec3(0.0);
}
void fragment() {
    vec2 uv = UV;
    if (wind_atlas) {
        vec2 half_texel = 0.5 / vec2(textureSize(wind_texture,0));
        uv = wind_uv.xy + clamp(fract(uv) * wind_uv.zw, half_texel, wind_uv.zw - half_texel);
    }
    vec4 color = texture(wind_texture, uv) * tint;
    if (color.a < wind_cutoff || clip_depth > wind_clear_depth) discard;
    ALBEDO = color.rgb + emission;
}
