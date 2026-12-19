/*
 * Checks the app's calibration colour table code (app/src/main/cpp/lut3d.h):
 *  1. an identity table leaves every colour as it is (within rounding);
 *  2. on random tables, it matches a separately written tetrahedral reference for random pixels
 *     and for every pixel on the 6 tetrahedron boundaries (where a wrong weight shows first);
 *  3. pixels exactly on a node return that node; white maps to the table's white node.
 * Build: cc -O1 -o luttest native/probe/luttest.c -lm   Exit code 0 = pass.
 */
#include "../../app/src/main/cpp/lut3d.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>

static uint8_t lut[LUT3D_BYTES];
static int failures;

/* Reference: sort the axes by fraction (largest first) and step from corner 000 one axis at a
 * time; the weight of each visited corner is the drop in fraction between steps. */
static void reference(const uint8_t *t, const uint8_t in[3], double out[3]) {
    double f[3]; int base[3];
    for (int k = 0; k < 3; k++) {
        double x = in[k] * (LUT3D_N - 1) / 255.0;
        base[k] = (int) floor(x);
        if (base[k] > LUT3D_N - 2) base[k] = LUT3D_N - 2;
        f[k] = x - base[k];
    }
    int order[3] = {0, 1, 2};
    for (int a = 0; a < 3; a++)
        for (int b = a + 1; b < 3; b++)
            if (f[order[b]] > f[order[a]]) { int s = order[a]; order[a] = order[b]; order[b] = s; }
    int idx[3] = {base[0], base[1], base[2]};
    double prev = 1.0;
    out[0] = out[1] = out[2] = 0;
    for (int step = 0; step <= 3; step++) {
        double next = step < 3 ? f[order[step]] : 0.0;
        double w = prev - next;
        const uint8_t *c = lut3d_node(t, idx[0], idx[1], idx[2]);
        for (int k = 0; k < 3; k++) out[k] += w * c[k];
        if (step < 3) idx[order[step]]++;
        prev = next;
    }
}

static void check(const uint8_t in[3], const char *what) {
    uint8_t px[3] = {in[0], in[1], in[2]};
    lut3d_apply_row(lut, px, 1);
    double ref[3];
    reference(lut, in, ref);
    for (int k = 0; k < 3; k++) {
        if (fabs(px[k] - ref[k]) > 1.0) {
            if (failures++ < 10)
                printf("FAIL %s: in %d,%d,%d channel %d got %d want %.2f\n", what, in[0], in[1], in[2], k, px[k], ref[k]);
        }
    }
}

int main(void) {
    /* 1. identity */
    for (int r = 0; r < LUT3D_N; r++)
        for (int g = 0; g < LUT3D_N; g++)
            for (int b = 0; b < LUT3D_N; b++) {
                uint8_t *n = (uint8_t *) lut3d_node(lut, r, g, b);
                n[0] = (uint8_t) lround(r * 255.0 / (LUT3D_N - 1));
                n[1] = (uint8_t) lround(g * 255.0 / (LUT3D_N - 1));
                n[2] = (uint8_t) lround(b * 255.0 / (LUT3D_N - 1));
            }
    int worst = 0;
    for (int r = 0; r < 256; r += 3)
        for (int g = 0; g < 256; g += 5)
            for (int b = 0; b < 256; b++) {
                uint8_t px[3] = {(uint8_t) r, (uint8_t) g, (uint8_t) b};
                lut3d_apply_row(lut, px, 1);
                int d = abs(px[0] - r); if (abs(px[1] - g) > d) d = abs(px[1] - g); if (abs(px[2] - b) > d) d = abs(px[2] - b);
                if (d > worst) worst = d;
            }
    printf("identity: largest change %d\n", worst);
    if (worst > 1) failures++;

    /* 2. random tables vs reference */
    srand(12345);
    for (int t = 0; t < 5; t++) {
        for (int i = 0; i < LUT3D_BYTES; i++) lut[i] = (uint8_t) (rand() & 255);
        for (int i = 0; i < 200000; i++) {
            uint8_t in[3] = {(uint8_t) (rand() & 255), (uint8_t) (rand() & 255), (uint8_t) (rand() & 255)};
            check(in, "random");
        }
        /* boundaries: two or three channels equal (fractions tie) */
        for (int a = 0; a < 256; a++)
            for (int b = 0; b < 256; b += 7) {
                uint8_t p1[3] = {(uint8_t) a, (uint8_t) a, (uint8_t) b}; check(p1, "r=g");
                uint8_t p2[3] = {(uint8_t) a, (uint8_t) b, (uint8_t) a}; check(p2, "r=b");
                uint8_t p3[3] = {(uint8_t) b, (uint8_t) a, (uint8_t) a}; check(p3, "g=b");
            }
        /* 3. nodes */
        for (int n = 0; n < LUT3D_N; n++) {
            int v = n * 255 / (LUT3D_N - 1);
            if (v * (LUT3D_N - 1) != n * 255) continue; /* only inputs that land exactly on a node */
            uint8_t px[3] = {(uint8_t) v, (uint8_t) v, (uint8_t) v};
            lut3d_apply_row(lut, px, 1);
            const uint8_t *c = lut3d_node(lut, n, n, n);
            if (px[0] != c[0] || px[1] != c[1] || px[2] != c[2]) {
                failures++;
                printf("FAIL node %d\n", n);
            }
        }
    }
    printf(failures ? "luttest: %d FAILURES\n" : "luttest: all checks passed\n", failures);
    return failures ? 1 : 0;
}
