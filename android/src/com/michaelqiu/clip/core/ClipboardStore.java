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
    private final android.content.SharedPreferences prefs;
    private String lastHash = "";
    /**
     * Hashes this app has written to the clipboard. The change poll compares
     * against a single lastHash, but the clipboard can be cleared by another
     * app in between, which resets lastHash to the empty string. The next
     * poll then sees the very same content we wrote before and records it as
     * a fresh local copy, which then travels back to the sender. Remembering
     * every hash we wrote closes that path.
     */
    private final java.util.Set<String> writtenHashes =
            new java.util.LinkedHashSet<String>();

    private ClipboardStore(Context c) {
        cm = (ClipboardManager) c.getSystemService(Context.CLIPBOARD_SERVICE);
        prefs = c.getSharedPreferences("clip_state", Context.MODE_PRIVATE);
        // Persisted so a process restart can tell whether the clipboard
        // changed while nobody was watching, and record it on startup.
        lastHash = prefs.getString("last_hash", "");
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

        // Let the clip say what it is. Several apps attach a content URI to a
        // plain *text* copy (a file backing the selection, an HTML variant),
        // and taking the URI whenever one was present turned those copies into
        // image items on the other device: the user copied text and a picture
        // arrived. ClipDescription.getMimeType is what the copying app
        // declared, so use it to pick the order, and keep the old image-first
        // reading only for clips that declare nothing usable.
        String mime = null;
        try {
            if (cd.getDescription() != null) mime = cd.getDescription().getMimeType(0);
        } catch (Exception ignored) {
            // A malformed description must not lose the copy entirely.
        }
        boolean declaresMedia = mime != null
                && (mime.startsWith("image/") || mime.startsWith("video/")
                    || mime.startsWith("audio/"));
        boolean declaresText = mime != null
                && (mime.startsWith("text/") || "application/rss+xml".equals(mime));

        if (declaresMedia && ci.getUri() != null) {
            PasteItem img = readImage(ci.getUri());
            if (img != null) return img;
        }

        CharSequence t = ci.getText();
        if (t != null) {
            String s = t.toString();
            if (!s.isEmpty()) {
                PasteItem item = new PasteItem(PasteItem.md5(s), s.getBytes().length);
                if (s.startsWith("http://") || s.startsWith("https://")) {
                    item.url = s;
                } else {
                    item.text = s;
                }
                return item;
            }
        }

        // No usable text: this is the picture-with-a-label case, and the
        // image is what the user expects to sync.
        if (!declaresText && ci.getUri() != null) {
            PasteItem img = readImage(ci.getUri());
            if (img != null) return img;
        }
        return null;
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
            // Hash the content, not the path. The path used to carry a fresh
            // UUID and timestamp on every read, so the change poll saw a new
            // hash every 400ms for the very same picture: it recorded a
            // duplicate each round and pushed it to the peers, which wrote it
            // back to their clipboard and started the cycle over. Hashing
            // the bytes makes a repeated read of the same picture return the
            // same hash, so the poll sees no change.
            String contentHash = PasteItem.md5(
                    java.util.Base64.getEncoder().encodeToString(pngBytes));
            // The file name follows the content hash, so the stored image is
            // reused instead of piling up one copy per poll round.
            String fileName = contentHash.toUpperCase() + ".png";
            String relative = instance + "/" + day + "/" + contentHash + "/" + fileName;

            java.io.File images = AppPaths.images();
            if (images == null) return null;
            java.io.File dir = new java.io.File(images, instance + "/" + day + "/" + contentHash);
            if (!dir.exists() && !dir.mkdirs()) return null;
            java.io.File out = new java.io.File(dir, fileName);
            if (!out.exists()) {
                java.io.FileOutputStream fos = new java.io.FileOutputStream(out);
                fos.write(pngBytes);
                fos.close();
            }

            PasteItem item = new PasteItem(
                    contentHash, pngBytes.length);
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
        String text = clipboardText(data.item);
        if (text == null) return;
        // Record the hash before touching the clipboard. The change poll
        // runs every 400ms and can land between the two statements: it read
        // the new clipboard contents while lastHash still held the old
        // value, took the write for a fresh local copy, recorded it and
        // pushed it back to the sender. That is how one received paste
        // turned into two rows on both sides.
        String hash = PasteItem.md5(text);
        lastHash = hash;
        synchronized (writtenHashes) {
            writtenHashes.add(hash);
            while (writtenHashes.size() > 64) {
                java.util.Iterator<String> it = writtenHashes.iterator();
                it.next();
                it.remove();
            }
        }
        prefs.edit().putString("last_hash", hash).apply();
        ClipData cd = ClipData.newPlainText("michaelclip", text);
        cm.setPrimaryClip(cd);
        // Mark what we just wrote as already seen. Without this the change
        // poll would read it back, record it as a new local copy and push it
        // straight back to the sender.
    }

    /**
     * The text form of an item that can round-trip through the clipboard, or
     * null when there is nothing to write (images and files need a content
     * URI, which the receive path does not mint yet).
     */
    public static String clipboardText(PasteItem item) {
        if (item == null) return null;
        if (item.text != null) return item.text;
        if (item.url != null) return item.url;
        if (item.html != null) return item.html;
        return null;
    }

    /**
     * ClipboardManager has no change counter, so the change is decided by
     * comparing the content hash of a single read.
     *
     * Returns the item that was compared, or null when nothing new happened.
     * Callers must not follow this with a second current(): the earlier
     * pattern was {@code hasChanged() ? current() : null}, which read the
     * clipboard twice. hasChanged() advanced lastHash from its own read, and
     * by the time the follow-up current() ran the user could already have
     * copied something else. The item that triggered the detection was then
     * dropped and the *later* one recorded instead, and because lastHash held
     * the dropped item's hash the next poll saw a change again and recorded
     * that same later item a second time. A quick pair of copies therefore
     * reached the peer as only the second one, plus a duplicate: the user
     * copied A and the other device showed B.
     */
    public synchronized PasteItem pollChange() {
        PasteItem now = current();
        String h = now == null ? "" : now.hash;
        if (!h.isEmpty()) {
            synchronized (writtenHashes) {
                if (writtenHashes.contains(h)) {
                    // This exact content was written by the receive path.
                    // Recording it again would only send the same paste back
                    // to the device it came from.
                    lastHash = h;
                    prefs.edit().putString("last_hash", h).apply();
                    return null;
                }
            }
        }
        if (h.equals(lastHash)) return null;
        lastHash = h;
        prefs.edit().putString("last_hash", h).apply();
        return now;
    }
}
