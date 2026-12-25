// The way from the scope's picture to the screen in SPT 4.1.x was a film's curve: darks more than halved, middles kept, brights
// held back (measured there: 0.024 -> 0.0075, 0.065 -> 0.038, 0.177 -> 0.155, 0.79 -> 0.54, 1.5 -> 0.79). The clip-ons' look was
// settled through it. In 5.0.0 the picture arrives as it is, only weaker, and cut off at white: the curve is ours to put on.
#define CLIPON_ARRIVES 0.88
// what x = c / (1 - 0.55 c) + 0.0265 c / (c + 0.005) gives, solved for c
float3 ClipOnFilm(float3 x)
{
    x = max(x, 0.0);
    float3 a = 0.98543 + 0.55 * x, b = 0.0315 - 0.99725 * x;
    return saturate((sqrt(b * b + 0.02 * a * x) - b) / (2.0 * a) / CLIPON_ARRIVES);
}
