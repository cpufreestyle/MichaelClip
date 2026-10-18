package com.michaelqiu.clip.core;

import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;

/**
 * Clipboard access plus a change-count poll, mirrors
 * com.crosspaste.paste.MacosPasteboardService.
 */
public final class ClipboardStore {
    private static ClipboardStore instance;
    private final ClipboardManager cm;
    private int lastCount;

    private ClipboardStore(Context c) {
        cm = (ClipboardManager) c.getSystemService(Context.CLIPBOARD_SERVICE);
        lastCount = 0;
    }

    public static synchronized ClipboardStore get(Context c) {
        if (instance == null) {
            instance = new ClipboardStore(c);
        }
        return instance;
    }

    /** Primary clip as a PasteItem, or null when the clipboard holds nothing usable. */
    public PasteItem current() {
        if (!cm.hasPrimaryClip()) return null;
        ClipData cd = cm.getPrimaryClip();
        if (cd == null || cd.getItemCount() == 0) return null;
        ClipData.Item ci = cd.getItemAt(0);

        // Images first: a copied picture also carries a text label, and the
        // image is what the user expects to sync.
        if (ci.getUri() != null) {
            PasteItem img = readImage(ci.getUri());
            if (img != null) return img;
        }

        CharSequence t = ci.getText();
        if (t == null) return null;
        String s = t.toString();
        PasteItem item = new PasteItem(PasteItem.md5(s), s.getBytes().length);
        if (s.startsWith("http://") || s.startsWith("https://")) {
            item.url = s;
        } else {
            item.text = s;
        }
        return item;
    }

    /**
     * Copies an image URI into the app's image directory and returns the
     * matching PasteItem, mirroring the macOS ImagesPasteItem shape.
     */
    private PasteItem readImage(android.net.Uri uri) {
        try {
            android.content.Context c = AppContext.get();
            byte[] bytes;
            String mime = c.getContentResolver().getType(uri);
            java.io.InputStream is = c.getContentResolver().openInputStream(uri);
            if (is == null) return null;
            java.io.ByteArrayOutputStream bos = new java.io.ByteArrayOutputStream();
            byte[] buf = new byte[8192];
            int n;
            while ((n = is.read(buf)) > 0) bos.write(buf, 0, n);
            is.close();
            bytes = bos.toByteArray();
            if (bytes.length == 0) return null;

            // Normalise to PNG so both sides store the same container.
            android.graphics.Bitmap bmp = android.graphics.BitmapFactory.decodeByteArray(bytes, 0, bytes.length);
            if (bmp == null) return null;
            java.io.ByteArrayOutputStream png = new java.io.ByteArrayOutputStream();
            bmp.compress(android.graphics.Bitmap.CompressFormat.PNG, 100, png);
            byte[] pngBytes = png.toByteArray();

            String instance = DeviceIdentity.appInstanceId();
            String day = new java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.US)
                    .format(new java.util.Date());
            long id = System.currentTimeMillis();
            String fileName = java.util.UUID.randomUUID().toString().toUpperCase() + ".png";
            String relative = instance + "/" + day + "/" + id + "/" + fileName;

            java.io.File dir = new java.io.File(
                    new java.io.File(AppPaths.images(), instance + "/" + day + "/" + id), "");
            if (!dir.exists() && !dir.mkdirs()) return null;
            java.io.File out = new java.io.File(dir, fileName);
            java.io.FileOutputStream fos = new java.io.FileOutputStream(out);
            fos.write(pngBytes);
            fos.close();

            PasteItem item = new PasteItem(
                    PasteItem.md5(relative), pngBytes.length);
            item.relativePath = relative;
            item.basePath = "images";
            item.identifiers = (mime != null ? mime : "image/png");
            item.count = 1;
            return item;
        } catch (Exception e) {
            return null;
        }
    }

    public void write(PasteData data) {
        ClipData cd = ClipData.newPlainText("michaelclip", data.item.preview());
        cm.setPrimaryClip(cd);
    }

    public boolean hasChanged() {
        // ClipboardManager has no change counter, so compare the content hash.
        PasteItem now = current();
        String h = now == null ? "" : now.hash;
        boolean changed = !h.equals(lastHash);
        lastHash = h;
        return changed;
    }

    private String lastHash = "";
}
