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

    private static PasteStore instance;
    private final List<PasteData> items = new ArrayList<PasteData>();
    private final File file;

    private PasteStore(Context c) {
        this.file = new File(AppPaths.userData(), FILE);
        AppPaths.ensureAllExist();
        load();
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
    }

    public synchronized void clear() {
        items.clear();
        if (file.exists() && !file.delete()) {
            Log.w(TAG, "could not delete " + file);
        }
    }

    /** Persists a mutation of an already-stored entry (favorite toggle etc). */
    public synchronized void update(PasteData data) {
        for (int i = 0; i < items.size(); i++) {
            if (items.get(i).id == data.id) {
                items.set(i, data);
                save();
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
