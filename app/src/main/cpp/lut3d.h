/*
 * Calibration colour table (3D LUT) for printing: maps each RGB pixel to the RGB that makes
 * Gutenprint's output look like Canon's own driver. Built offline by tools/calibration (see its
 * README) from a scan of the same chart printed both ways.
 *
 * File format: LUT3D_N^3 nodes, each 3 bytes (R, G, B), red index slowest, blue fastest; node
 * (r, g, b) stands for input (r, g, b) * 255 / (LUT3D_N - 1). LUT3D_BYTES bytes in all.
 *
 * Interpolation is tetrahedral: the cube between 8 nodes is split along its grey diagonal into 6
 * tetrahedra, and each pixel blends the 4 corners of the one it falls in. Greys stay on the grey
 * diagonal, and only 4 nodes are read per pixel. Header-only so the host test runs this exact code.
 */
#ifndef PRINTPREP_LUT3D_H
#define PRINTPREP_LUT3D_H

#include <stdint.h>

#define LUT3D_N 33
#define LUT3D_BYTES (LUT3D_N * LUT3D_N * LUT3D_N * 3)

static inline const uint8_t *lut3d_node(const uint8_t *lut, int r, int g, int b) {
    return lut + ((r * LUT3D_N + g) * LUT3D_N + b) * 3;
}

/* Applies [lut] in place to [width] packed RGB8 pixels. */
static inline void lut3d_apply_row(const uint8_t *lut, uint8_t *rgb, int width) {
    const float scale = (float) (LUT3D_N - 1) / 255.0f;
    for (int i = 0; i < width; i++) {
        uint8_t *px = rgb + i * 3;
        float rf = px[0] * scale, gf = px[1] * scale, bf = px[2] * scale;
        int r0 = (int) rf, g0 = (int) gf, b0 = (int) bf;
        if (r0 > LUT3D_N - 2) r0 = LUT3D_N - 2;
        if (g0 > LUT3D_N - 2) g0 = LUT3D_N - 2;
        if (b0 > LUT3D_N - 2) b0 = LUT3D_N - 2;
        float dr = rf - r0, dg = gf - g0, db = bf - b0;

        /* The tetrahedron is fixed by the order of the three fractions: walk from corner 000 to
         * 111 stepping first along the axis with the largest fraction. Weights are
         * (1 - largest), (largest - middle), (middle - smallest), smallest. */
        const uint8_t *c0 = lut3d_node(lut, r0, g0, b0);
        const uint8_t *c3 = lut3d_node(lut, r0 + 1, g0 + 1, b0 + 1);
        const uint8_t *c1, *c2;
        float hi, mid, lo;
        if (dr >= dg) {
            if (dg >= db) {        /* r >= g >= b */
                c1 = lut3d_node(lut, r0 + 1, g0, b0); c2 = lut3d_node(lut, r0 + 1, g0 + 1, b0);
                hi = dr; mid = dg; lo = db;
            } else if (dr >= db) { /* r >= b > g */
                c1 = lut3d_node(lut, r0 + 1, g0, b0); c2 = lut3d_node(lut, r0 + 1, g0, b0 + 1);
                hi = dr; mid = db; lo = dg;
            } else {               /* b > r >= g */
                c1 = lut3d_node(lut, r0, g0, b0 + 1); c2 = lut3d_node(lut, r0 + 1, g0, b0 + 1);
                hi = db; mid = dr; lo = dg;
            }
        } else {
            if (db >= dg) {        /* b >= g > r */
                c1 = lut3d_node(lut, r0, g0, b0 + 1); c2 = lut3d_node(lut, r0, g0 + 1, b0 + 1);
                hi = db; mid = dg; lo = dr;
            } else if (db >= dr) { /* g > b >= r */
                c1 = lut3d_node(lut, r0, g0 + 1, b0); c2 = lut3d_node(lut, r0, g0 + 1, b0 + 1);
                hi = dg; mid = db; lo = dr;
            } else {               /* g > r > b */
                c1 = lut3d_node(lut, r0, g0 + 1, b0); c2 = lut3d_node(lut, r0 + 1, g0 + 1, b0);
                hi = dg; mid = dr; lo = db;
            }
        }
        float w0 = 1.0f - hi, w1 = hi - mid, w2 = mid - lo, w3 = lo;
        for (int k = 0; k < 3; k++) {
            float v = w0 * c0[k] + w1 * c1[k] + w2 * c2[k] + w3 * c3[k] + 0.5f;
            px[k] = (uint8_t) (v < 0.0f ? 0 : (v > 255.0f ? 255 : (int) v));
        }
    }
}

#endif
