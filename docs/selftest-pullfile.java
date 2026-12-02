// JVM self-test for the file-path rules that decide where an image or file
// item is read from. It compiles the real Android class (FilePaths has no
// Android imports) instead of a copy, so the assertions cover shipped code.
//
// Run:  javac -d /tmp/mc_pf android/src/com/michaelqiu/clip/core/FilePaths.java docs/selftest-pullfile.java
//       java -cp /tmp/mc_pf com.michaelqiu.clip.core.SelfTestPullFile
// The class is package-private so the file name does not have to match it,
// the same convention docs/selftest-knownpeers.java uses.

package com.michaelqiu.clip.core;

import java.io.File;
import java.io.IOException;

final class SelfTestPullFile {
    static int failures = 0;

    static void check(String name, boolean cond) {
        System.out.println((cond ? "PASS " : "FAIL ") + name);
        if (!cond) failures++;
    }

    public static void main(String[] args) throws IOException {
        // 1. The image case that motivated the fix: an item carries
        //    relativePathList entries relative to the instance folder, while
        //    basePath names the "images" directory.
        check("base is prepended when the relative path lacks it",
                "images/APP-1/2026-12-02/1234/abcd.png"
                        .equals(FilePaths.joinRelative("images", "APP-1/2026-12-02/1234/abcd.png")));

        // 2. A sender that already included the base must not be prefixed
        //    twice: "images/images/..." would 404.
        check("base is not prepended twice",
                "images/APP-1/abcd.png"
                        .equals(FilePaths.joinRelative("images", "images/APP-1/abcd.png")));

        // 3. No base at all: the relative path is used as is.
        check("an empty base leaves the path alone",
                "APP-1/abcd.png".equals(FilePaths.joinRelative("", "APP-1/abcd.png")));
        check("a null base leaves the path alone",
                "APP-1/abcd.png".equals(FilePaths.joinRelative(null, "APP-1/abcd.png")));

        // 4. Slashes at the seams must not produce "images//APP-1".
        check("a trailing slash on the base is trimmed",
                "images/APP-1/abcd.png".equals(FilePaths.joinRelative("images/", "APP-1/abcd.png")));
        check("a leading slash on the relative path is trimmed",
                "images/APP-1/abcd.png".equals(FilePaths.joinRelative("images", "/APP-1/abcd.png")));

        // 5. Traversal must not escape the data directory.
        check("a parent traversal is still refused by the containment check",
                !FilePaths.isInside(new File("/tmp/mc-root"), new File("/tmp/mc-root/../outside.txt")));
        check("a file inside the root is accepted",
                FilePaths.isInside(new File("/tmp/mc-root"), new File("/tmp/mc-root/images/a.png")));
        check("the root itself is not a readable target",
                !FilePaths.isInside(new File("/tmp/mc-root"), new File("/tmp/mc-root")));
        check("a sibling directory sharing the prefix is refused",
                !FilePaths.isInside(new File("/tmp/mc-root"), new File("/tmp/mc-root-evil/a.png")));

        System.out.println(failures == 0 ? "ALL PASS" : (failures + " FAILED"));
        if (failures > 0) System.exit(1);
    }
}
