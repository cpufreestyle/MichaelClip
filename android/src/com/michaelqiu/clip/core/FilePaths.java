package com.michaelqiu.clip.core;

import java.io.File;
import java.io.IOException;

/**
 * Path handling for file-backed clipboard items (images, files).
 *
 * The sender may address the bytes either as "<base>/<rel>" or with the base
 * passed separately: an image item carries relativePathList entries like
 * "<appInstanceId>/<date>/<id>/<file>" plus a separate basePath of "images".
 * All three platforms (macOS, Windows, Android) must resolve those to the
 * same file, so the join rule lives here rather than inline in each server.
 *
 * Deliberately free of Android imports so the JVM self-test can compile and
 * exercise the real code instead of a copy of it.
 */
public final class FilePaths {
    private FilePaths() {}

    /**
     * Joins a base directory with a relative path.
     *
     * When the relative path already starts with "<base>/" it is used as is,
     * so a sender that sends the full path is not double-prefixed. An empty
     * base leaves the relative path untouched.
     */
    public static String joinRelative(String base, String rel) {
        if (rel == null) return "";
        if (base == null || base.isEmpty()) return rel;
        String cleanBase = trimSlashes(base);
        if (cleanBase.isEmpty()) return rel;
        if (rel.startsWith(cleanBase + "/")) return rel;
        return cleanBase + "/" + trimSlashes(rel);
    }

    /**
     * True when the resolved target stays inside the root.
     *
     * A peer may ask for any path; ".." segments must not escape the data
     * directory. The comparison is on the canonical paths, so symlinks are
     * resolved before the check.
     */
    public static boolean isInside(File root, File target) {
        try {
            String rootPath = root.getCanonicalPath();
            String targetPath = target.getCanonicalPath();
            if (targetPath.equals(rootPath)) return false;
            return targetPath.startsWith(rootPath.endsWith(File.separator)
                    ? rootPath : rootPath + File.separator);
        } catch (IOException e) {
            return false;
        }
    }

    private static String trimSlashes(String s) {
        int start = 0;
        int end = s.length();
        while (start < end && s.charAt(start) == '/') start++;
        while (end > start && s.charAt(end - 1) == '/') end--;
        return s.substring(start, end);
    }
}
