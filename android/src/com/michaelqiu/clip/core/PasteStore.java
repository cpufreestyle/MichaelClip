package com.michaelqiu.clip.core;

import android.content.Context;
import android.util.Log;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.File;
import java.util.ArrayList;
import java.util.List;

/**
 * Persisted paste list, shared by the capture poll and the sync inbox.
 * Mirrors the macOS PasteStore: newest first, capped so the file stays small.
 */
public final class PasteStore {
    private static final String TAG = "PasteStore";
    private static final String FILE = "pastes.json";
    private static final int MAX_ITEMS = 500;

    /** Fired on the main thread whenever the stored list changes. */
    public interface Listener {
        void onPasteStoreChanged();
    }

    private static PasteStore instance;
    private final List<PasteData> items = new ArrayList<PasteData>();
    private final File file;
    private final List<Listener> listeners = new ArrayList<Listener>();
    private final android.os.Handler mainHandler = new android.os.Handler(
            android.os.Looper.getMainLooper());

    private PasteStore(Context c) {
        // AppPaths.userData() walks AppContext; before Application.onCreate
        // has run there is no usable directory, so keep an empty in-memory
        // store rather than crashing on startup.
        this.file = (c != null)
                ? new File(AppPaths.userData(), FILE)
                : new File("/dev/null/michaelclip", FILE);
        if (c != null) AppPaths.ensureAllExist();
        if (c != null) load();
    }

    /** Register on the main thread; the callback also runs on the main thread. */
    public synchronized void addListener(Listener l) {
        if (l != null && !listeners.contains(l)) listeners.add(l);
    }

    public synchronized void removeListener(Listener l) {
        listeners.remove(l);
    }

    private void notifyChanged() {
        final List<Listener> snapshot;
        synchronized (this) {
            snapshot = new ArrayList<Listener>(listeners);
        }
        mainHandler.post(new Runnable() {
            @Override
            public void run() {
                for (Listener l : snapshot) {
                    try {
                        l.onPasteStoreChanged();
                    } catch (Exception e) {
                        Log.w(TAG, "listener failed", e);
                    }
                }
            }
        });
    }

    public static synchronized PasteStore get(Context c) {
        if (instance == null) {
            instance = new PasteStore(c.getApplicationContext());
        }
        return instance;
    }

    /** Newest first. Callers render this directly. */
    public synchronized List<PasteData> all() {
        return new ArrayList<PasteData>(items);
    }

    /**
     * Adds at the top and persists. A copy that arrives from a relay within a
     * couple of seconds of the item it duplicates is dropped: the fan-out sends
     * every paste to every other peer, so without this the list fills with
     * copies of the same content.
     */
    public synchronized void add(PasteData data) {
        for (int i = 0; i < items.size(); i++) {
            if (items.get(i).hash != null && items.get(i).hash.equals(data.hash)) {
                if (i == 0 && Math.abs(items.get(0).createTime - data.createTime) < 2000) {
                    return;
                }
                items.remove(i);
                break;
            }
        }
        items.add(0, data);
        while (items.size() > MAX_ITEMS) {
            items.remove(items.size() - 1);
        }
        save();
        notifyChanged();
    }

    public synchronized void clear() {
        items.clear();
        if (file.exists() && !file.delete()) {
            Log.w(TAG, "could not delete " + file);
        }
        notifyChanged();
    }

    /** Persists a mutation of an already-stored entry (favorite toggle etc). */
    public synchronized void update(PasteData data) {
        for (int i = 0; i < items.size(); i++) {
            if (items.get(i).id == data.id) {
                items.set(i, data);
                save();
                notifyChanged();
                return;
            }
        }
    }

    private void save() {
        final List<PasteData> copy = new ArrayList<PasteData>(items);
        new Thread(new Runnable() {
            @Override
            public void run() {
                try {
                    JSONArray arr = new JSONArray();
                    for (PasteData d : copy) {
                        arr.put(encode(d));
                    }
                    File tmp = new File(file.getParentFile(), FILE + ".tmp");
                    java.io.FileOutputStream fos = new java.io.FileOutputStream(tmp);
                    fos.write(arr.toString().getBytes(java.nio.charset.StandardCharsets.UTF_8));
                    fos.flush();
                    fos.close();
                    if (!tmp.renameTo(file)) {
                        if (file.delete()) {
                            tmp.renameTo(file);
                        }
                    }
                } catch (Exception e) {
                    Log.w(TAG, "save failed", e);
                }
            }
        }).start();
    }

    private void load() {
        if (!file.exists()) return;
        try {
            java.io.ByteArrayOutputStream baos = new java.io.ByteArrayOutputStream();
            java.io.FileInputStream fis = new java.io.FileInputStream(file);
            byte[] buf = new byte[4096];
            int n;
            while ((n = fis.read(buf)) != -1) {
                baos.write(buf, 0, n);
            }
            fis.close();
            JSONArray arr = new JSONArray(baos.toString("UTF-8"));
            for (int i = 0; i < arr.length(); i++) {
                PasteData d = decode(arr.getJSONObject(i));
                if (d != null) items.add(d);
            }
        } catch (Exception e) {
            Log.w(TAG, "load failed", e);
        }
    }

    private static JSONObject encode(PasteData d) throws Exception {
        JSONObject o = new JSONObject();
        o.put("id", d.id);
        o.put("appInstanceId", d.appInstanceId);
        o.put("favorite", d.favorite);
        o.put("pasteType", d.pasteType);
        o.put("source", d.source);
        o.put("size", d.size);
        o.put("hash", d.hash);
        o.put("createTime", d.createTime);
        o.put("remote", d.remote);
        PasteItem it = d.item;
        if (it.text != null) o.put("text", it.text);
        if (it.url != null) o.put("url", it.url);
        if (it.html != null) o.put("html", it.html);
        if (it.color != null) o.put("color", it.color);
        // The file reference has to survive a restart. Without it a stored
        // image comes back as an IMAGE-typed row with no path, and the list
        // tries to build an icon from an empty label.
        if (it.relativePath != null) {
            o.put("relativePath", it.relativePath);
            o.put("basePath", it.basePath);
            o.put("identifiers", it.identifiers);
            o.put("count", it.count);
        }
        return o;
    }

    private static PasteData decode(JSONObject o) {
        try {
            String hash = o.optString("hash", "");
            PasteItem item = new PasteItem(hash, o.optLong("size", 0));
            item.text = o.optString("text", null);
            item.url = o.optString("url", null);
            item.html = o.optString("html", null);
            item.color = o.optString("color", null);
            item.relativePath = o.optString("relativePath", null);
            item.basePath = o.optString("basePath", null);
            item.identifiers = o.optString("identifiers", null);
            item.count = o.optInt("count", 0);
            PasteData d = new PasteData(o.optLong("id", 0), item,
                    o.optInt("pasteType", 0));
            d.appInstanceId = o.optString("appInstanceId", "");
            d.favorite = o.optBoolean("favorite", false);
            d.source = o.optString("source", "");
            d.createTime = o.optLong("createTime", 0);
            d.remote = o.optBoolean("remote", false);
            return d;
        } catch (Exception e) {
            return null;
        }
    }
}
