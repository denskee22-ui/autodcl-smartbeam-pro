package com.autodcl.smartbeam.link

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Test

class FrameMathTest {
    // 3×2 image:  1 2 3
    //             4 5 6
    private val img = byteArrayOf(1, 2, 3, 4, 5, 6)

    @Test fun rotateGray_allQuadrants() {
        val (r90, w90, h90) = FrameMath.rotateGray(img, 3, 2, 90)
        assertEquals(2, w90); assertEquals(3, h90)
        assertArrayEquals(byteArrayOf(4, 1, 5, 2, 6, 3), r90)      // 4 1 / 5 2 / 6 3
        assertArrayEquals(byteArrayOf(6, 5, 4, 3, 2, 1), FrameMath.rotateGray(img, 3, 2, 180).first)
        val (r270, w270, h270) = FrameMath.rotateGray(img, 3, 2, 270)
        assertEquals(2, w270); assertEquals(3, h270)
        assertArrayEquals(byteArrayOf(3, 6, 2, 5, 1, 4), r270)     // 3 6 / 2 5 / 1 4
        assertArrayEquals(img, FrameMath.rotateGray(img, 3, 2, 0).first)
    }

    @Test fun rotateIntrinsics_followsThePixels() {
        // A principal point on pixel (x=2, y=0) of the 3×2 image (value 3) must land where that pixel lands.
        val k = doubleArrayOf(100.0, 120.0, 2.0, 0.0)
        assertArrayEquals(doubleArrayOf(120.0, 100.0, 1.0, 2.0), FrameMath.rotateIntrinsics(k, 3, 2, 90), 1e-12)   // value 3 at (1,2)
        assertArrayEquals(doubleArrayOf(100.0, 120.0, 0.0, 1.0), FrameMath.rotateIntrinsics(k, 3, 2, 180), 1e-12)  // value 3 at (0,1)
        assertArrayEquals(doubleArrayOf(120.0, 100.0, 0.0, 0.0), FrameMath.rotateIntrinsics(k, 3, 2, 270), 1e-12)  // value 3 at (0,0)
    }

    @Test fun uprightRotation_rearCamera() {
        // Typical rear camera (sensor orientation 90): portrait needs 90° CW; landscape with the top of the phone to the left needs none.
        assertEquals(90, FrameMath.uprightRotation(90, FrameMath.deviceOrientationCw(0.0, 9.81)))
        assertEquals(0, FrameMath.uprightRotation(90, FrameMath.deviceOrientationCw(9.81, 0.0)))
        assertEquals(180, FrameMath.uprightRotation(90, FrameMath.deviceOrientationCw(-9.81, 0.0)))
    }

    @Test fun poseAngles_cameraLevelAndTilted() {
        // Phone standing in landscape, camera horizontal: pitch 0, roll 0.
        val (p0, r0) = FrameMath.poseAngles(9.81, 0.0, 0.0)
        assertEquals(0.0, p0, 1e-9); assertEquals(0.0, r0, 1e-9)
        // Camera (looking along −z) tilted 2° up: the up vector gains a −z component.
        val t = Math.toRadians(2.0)
        val (p2, _) = FrameMath.poseAngles(9.81 * Math.cos(t), 0.0, -9.81 * Math.sin(t))
        assertEquals(2.0, p2, 1e-9)
        // Rotated 1° about the camera axis away from square landscape.
        val a = Math.toRadians(91.0)
        val (_, r1) = FrameMath.poseAngles(9.81 * Math.sin(a), 9.81 * Math.cos(a), 0.0)
        assertEquals(1.0, r1, 1e-9)
    }
}
