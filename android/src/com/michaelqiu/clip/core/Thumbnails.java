package com.michaelqiu.clip.core;

import android.graphics.Bitmap;
import android.graphics.BitmapFactory;

import java.io.File;

/**
 * Safe thumbnail decoding for the small 32dp image markers in the clipboard
 * list and the keyboard.
 *
 * BitmapFactory.decodeFile() decodes the picture at full resolution. A pasted
 * photo from a desktop can be 6000x4000, which needs ~96 MB of bitmap memory
 * on its own; decoding one while the list is being built throws OutOfMemoryError
 * on the main thread and the app dies with "keeps stopping". Decode a
 * downsampled sample instead, and never let a bad file take the UI down.
 */
public final class Thumbnails {
    private Thumbnails() {}

    /** Decodes a bitmap small enough for a list icon, or null if it fails. */
    public static Bitmap decode(File file, int sizePx) {
        if (file == null || !file.exists() || sizePx <= 0) return null;
        try {
            BitmapFactory.Options bounds = new BitmapFactory.Options();
            bounds.inJustDecodeBounds = true;
            BitmapFactory.decodeFile(file.getAbsolutePath(), bounds);
            if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return null;

            int sample = Math.min(bounds.outWidth / sizePx, bounds.outHeight / sizePx);
            if (sample < 1) sample = 1;

            BitmapFactory.Options opts = new BitmapFactory.Options();
            opts.inSampleSize = sample;
            // The list only needs a thumbnail. RGB_565 halves the memory of
            // every icon without a visible difference at 32dp.
            opts.inPreferredConfig = Bitmap.Config.RGB_565;
            Bitmap bitmap = BitmapFactory.decodeFile(file.getAbsolutePath(), opts);
            return bitmap;
        } catch (OutOfMemoryError e) {
            return null;
        } catch (Exception e) {
            return null;
        }
    }
}
