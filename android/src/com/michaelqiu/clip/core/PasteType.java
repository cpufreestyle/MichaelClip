package com.michaelqiu.clip.core;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/**
 * PasteData / PasteItem / PasteType, mirrors com.crosspaste.paste.* from the
 * desktop app so the two sides speak the same wire shape.
 */
public final class PasteType {
    public static final int INVALID = -1;
    public static final int TEXT = 0;
    public static final int URL = 1;
    public static final int HTML = 2;
    public static final int FILE = 3;
    public static final int IMAGE = 4;
    public static final int RTF = 5;
    public static final int COLOR = 6;

    private PasteType() {}

    public static String name(int type) {
        switch (type) {
            case TEXT: return "text";
            case URL: return "link";
            case HTML: return "html";
            case FILE: return "file";
            case IMAGE: return "image";
            case RTF: return "rtf";
            case COLOR: return "color";
            default: return "invalid";
        }
    }

    public static int priority(int type) {
        switch (type) {
            case TEXT: return 0;
            case URL: return 1;
            case IMAGE: return 2;
            case RTF: return 3;
            case HTML: return 4;
            case COLOR: return 5;
            case FILE: return 6;
            default: return -1;
        }
    }

    public static int resId(int type) {
        switch (type) {
            case TEXT: return com.michaelqiu.clip.R.string.type_text;
            case URL: return com.michaelqiu.clip.R.string.type_url;
            case HTML: return com.michaelqiu.clip.R.string.type_html;
            case FILE: return com.michaelqiu.clip.R.string.type_file;
            case IMAGE: return com.michaelqiu.clip.R.string.type_image;
            case RTF: return com.michaelqiu.clip.R.string.type_rtf;
            case COLOR: return com.michaelqiu.clip.R.string.type_color;
            default: return com.michaelqiu.clip.R.string.type_text;
        }
    }

    /** Icon background / foreground colour pairs, mirrors IconColor LIGHT_*. */
    public static int iconBg(int type) {
        switch (type) {
            case TEXT: return com.michaelqiu.clip.R.color.icon_text_bg;
            case URL: return com.michaelqiu.clip.R.color.icon_url_bg;
            case HTML: return com.michaelqiu.clip.R.color.icon_html_bg;
            case FILE: return com.michaelqiu.clip.R.color.icon_file_bg;
            case IMAGE: return com.michaelqiu.clip.R.color.icon_image_bg;
            case RTF: return com.michaelqiu.clip.R.color.icon_rtf_bg;
            case COLOR: return com.michaelqiu.clip.R.color.icon_color_bg;
            default: return com.michaelqiu.clip.R.color.neutral_container;
        }
    }

    public static int iconFg(int type) {
        switch (type) {
            case TEXT: return com.michaelqiu.clip.R.color.icon_text_fg;
            case URL: return com.michaelqiu.clip.R.color.icon_url_fg;
            case HTML: return com.michaelqiu.clip.R.color.icon_html_fg;
            case FILE: return com.michaelqiu.clip.R.color.icon_file_fg;
            case IMAGE: return com.michaelqiu.clip.R.color.icon_image_fg;
            case RTF: return com.michaelqiu.clip.R.color.icon_rtf_fg;
            case COLOR: return com.michaelqiu.clip.R.color.icon_color_fg;
            default: return com.michaelqiu.clip.R.color.neutral;
        }
    }
}

