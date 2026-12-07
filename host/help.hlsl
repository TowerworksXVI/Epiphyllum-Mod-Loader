// Epiphyllum Mod Loader's in-game key list: draws help.dds in the top left corner of the screen while
// d3dx.ini's F1 toggle is on. GPL-3, like the 3DMigoto configuration that runs it.

// The key list image, with its colour already multiplied by its alpha. It shows at its own size on a
// screen 2160 pixels high and shrinks with the screen.
Texture2D<float4> panel : register(t100);

#ifdef VERTEX_SHADER
// The four corners of the screen, as a triangle strip. "across" runs 0 to 1 left to right and top to
// bottom, so the pixel shader can tell how many pixels high the screen is.
void main(uint id : SV_VertexID, out float4 pos : SV_Position0, out float2 across : TEXCOORD0)
{
	across = float2(id & 1, id >> 1);
	pos = float4(across.x * 2 - 1, 1 - across.y * 2, 0, 1);
}
#endif

#ifdef PIXEL_SHADER
// One pixel of the image. Outside the image is transparent.
float4 texel(int2 at, int2 size)
{
	if (any(at < 0) || any(at >= size))
		return 0;
	return panel.Load(int3(at, 0));
}

void main(float4 pos : SV_Position0, float2 across : TEXCOORD0, out float4 result : SV_Target0)
{
	uint width, height;
	panel.GetDimensions(width, height);
	int2 size = int2(width, height);

	// "across" goes from 0 to 1 down the screen, so from one row of pixels to the next it changes by
	// one over the screen's height.
	float screen_height = 1 / max(ddy(across.y), 1e-6);
	float scale = max(screen_height, 540) / 2160;
	float margin = 48;

	// Where this screen pixel falls in the image, in image pixels.
	float2 at = pos.xy / scale - margin - 0.5;
	if (any(at < -1) || any(at > size))
		discard;

	// The four image pixels around that point, blended by how near each is.
	int2 corner = int2(floor(at));
	float2 near = at - corner;
	result = lerp(
		lerp(texel(corner, size), texel(corner + int2(1, 0), size), near.x),
		lerp(texel(corner + int2(0, 1), size), texel(corner + int2(1, 1), size), near.x),
		near.y);
}
#endif
