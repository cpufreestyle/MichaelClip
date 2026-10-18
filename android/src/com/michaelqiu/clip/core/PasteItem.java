package com.michaelqiu.clip.core;

import org.json.JSONObject;

import java.security.MessageDigest;

/**
 * PasteItem, mirrors com.crosspaste.paste.item.PasteItem.
 */
public final class PasteItem {
    public String hash;
    public long size;
    public String text;
    public String url;
    public String html;
    public String color;
    // Image / file fields, mirroring ImagesPasteItem on the JVM side.
    public String relativePath;
    public String basePath;
    public String identifiers;
    public int count;

    public PasteItem(String hash, long size) {
        this.hash = hash;
        this.size = size;
    }

    public int type() {
        if (url != null) return PasteType.URL;
        if (html != null) return PasteType.HTML;
        if (color != null) return PasteType.COLOR;
        if (relativePath != null) {
            if (identifiers != null && identifiers.startsWith("image")) return PasteType.IMAGE;
            return PasteType.FILE;
        }
        if (text != null) return PasteType.TEXT;
        return PasteType.INVALID;
    }

    public boolean isImage() {
        return relativePath != null && identifiers != null && identifiers.startsWith("image");
    }

    /** Preview line shown in the list, mirrors TextPasteItem.previewText(). */
    public String preview() {
        if (text != null) return text;
        if (url != null) return url;
        if (html != null) return html;
        if (color != null) return color;
        return "";
    }

    /** MD5 of the stored payload, matches the desktop hash algorithm. */
    public static String md5(String s) {
        try {
            MessageDigest md = MessageDigest.getInstance("MD5");
            byte[] d = md.digest(s.getBytes("UTF-8"));
            StringBuilder sb = new StringBuilder(d.length * 2);
            for (byte b : d) {
                sb.append(Character.forDigit((b >> 4) & 0xF, 16));
                sb.append(Character.forDigit(b & 0xF, 16));
            }
            return sb.toString();
        } catch (Exception e) {
            return "";
        }
    }

    public JSONObject toJson() {
        JSONObject o = new JSONObject();
        try {
            o.put("hash", hash);
            o.put("size", size);
            o.put("type", type());
            if (text != null) o.put("text", text);
            if (url != null) o.put("url", url);
            if (html != null) o.put("html", html);
            if (color != null) o.put("color", color);
            if (relativePath != null) {
                o.put("relativePathList", new org.json.JSONArray().put(relativePath));
                o.put("basePath", basePath);
                o.put("identifiers", identifiers);
                o.put("count", count);
            }
        } catch (Exception ignored) {}
        return o;
    }
}

