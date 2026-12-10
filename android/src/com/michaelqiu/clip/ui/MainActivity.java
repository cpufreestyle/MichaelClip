package com.michaelqiu.clip.ui;

import android.app.Activity;

import com.michaelqiu.clip.core.DeviceIdentity;
import com.michaelqiu.clip.core.PasteRelay;
import android.content.ClipData;
import android.content.Intent;
import android.content.ClipboardManager;
import android.content.Context;
import android.graphics.Color;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.Editable;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.BaseAdapter;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import com.michaelqiu.clip.R;
import com.michaelqiu.clip.core.ClipboardStore;
import com.michaelqiu.clip.core.PasteData;
import com.michaelqiu.clip.core.PasteItem;
import com.michaelqiu.clip.core.PasteStore;
import com.michaelqiu.clip.core.PasteType;
import com.michaelqiu.clip.core.SyncClient;
import com.michaelqiu.clip.core.SyncServer;

import java.text.DateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.List;
import java.util.Locale;

/**
 * Main screen, mirrors com.crosspaste.ui.paste.side.SidePasteboardContentViewKt.
 * A single ListView plus a search bar and type filter chips, laid out with the
 * spacing scale from AppUISize.
 */
public final class MainActivity extends Activity {
    private final List<PasteData> all = new ArrayList<PasteData>();
    private final List<PasteData> shown = new ArrayList<PasteData>();
    private PasteAdapter adapter;
    private EditText search;
    private int typeFilter = -1;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final android.os.HandlerThread pollThread =
            new android.os.HandlerThread("clipboard-poll");
    private android.os.Handler pollHandler;
    /**
     * Clipboard poll interval. A copy that is overwritten before the next tick
     * cannot be recovered at all, so this is the only guard against the first of
     * two quick copies never reaching the peers; 400ms lost them.
     */
    private static final int POLL_MS = 150;

    private final Runnable poll = new Runnable() {
        @Override
        public void run() {
            // Reads the clipboard off the main thread: doing it here kept the
            // UI permanently busy, so it never went idle and taps on other
            // controls were dropped.
            //
            // One read for both the change decision and the recorded content:
            // see ClipboardStore.pollChange.
            final PasteItem item = store.pollChange();
            if (item != null) {
                handler.post(new Runnable() {
                    @Override
                    public void run() {
                        PasteData fresh = new PasteData(System.currentTimeMillis(), item, item.type());
                        fresh.appInstanceId = DeviceIdentity.appInstanceId();
                        fresh.source = "Android";
                        fresh.hash = item.hash;
                        fresh.size = item.size;
                        fresh.createTime = fresh.id;
                        PasteStore.get(MainActivity.this).add(fresh);
                        // Auto-sync: a fresh local copy goes to every paired device.
                        PasteRelay.get().forward(MainActivity.this, fresh, DeviceIdentity.appInstanceId());
                        // Surface a rejected push. The peer answers 403 when it
                        // holds no token for us, and without this the copy just
                        // silently never arrives on the other side.
                        String status = SyncClient.consumePushStatus();
                        if ("not-paired".equals(status)) {
                            Toast.makeText(MainActivity.this, R.string.sync_not_paired,
                                    Toast.LENGTH_LONG).show();
                        } else if (status != null && !status.isEmpty()) {
                            Toast.makeText(MainActivity.this, R.string.sync_failed,
                                    Toast.LENGTH_LONG).show();
                        }
                        reloadFromStore();
                        applyFilter();
                    }
                });
            }
            pollHandler.postDelayed(this, POLL_MS);
        }
    };
    private ClipboardStore store;

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        setContentView(R.layout.activity_main);

        SyncServer.get().start(13129);
        // The foreground service keeps the server and mDNS advertisement alive
        // after this Activity goes to the background. Android 12+ blocks
        // background FGS starts, and an adb-launched activity can be treated
        // as background at onCreate; defer to onResume via posted runnables.
        handler.post(new Runnable() {
            @Override
            public void run() {
                try {
                    startForegroundService(new Intent(MainActivity.this,
                            com.michaelqiu.clip.core.SyncService.class));
                } catch (Exception e) {
                    android.util.Log.w("MainActivity", "fgs start denied", e);
                }
                startService(new Intent(MainActivity.this,
                        com.michaelqiu.clip.core.BonjourService.class));
            }
        });

        store = ClipboardStore.get(this);
        search = (EditText) findViewById(R.id.search);
        ListView list = (ListView) findViewById(R.id.list);
        LinearLayout chips = (LinearLayout) findViewById(R.id.chips);

        adapter = new PasteAdapter(this, shown);
        list.setAdapter(adapter);
        PasteStore.get(this).addListener(storeListener);
        list.setOnItemClickListener(new android.widget.AdapterView.OnItemClickListener() {
            @Override
            public void onItemClick(android.widget.AdapterView<?> parent, View view, int position, long id) {
                PasteData d = shown.get(position);
                store.write(d);
                Toast.makeText(MainActivity.this, R.string.sent, Toast.LENGTH_SHORT).show();
            }
        });
        list.setEmptyView(findViewById(R.id.empty));

        // "This device" line, mirrors DevicesContentViewKt's header.
        TextView self = (TextView) findViewById(R.id.self_device);
        if (self != null) {
            self.setText(getString(R.string.this_device) + ": "
                    + com.michaelqiu.clip.core.DeviceIdentity.deviceName()
                    + "  ·  " + getString(R.string.listening_on) + " "
                    + SyncServer.get().port());
        }

        search.addTextChangedListener(new TextWatcher() {
            @Override
            public void afterTextChanged(Editable s) {
                applyFilter();
            }
            @Override
            public void beforeTextChanged(CharSequence s, int a, int b, int c) {}
            @Override
            public void onTextChanged(CharSequence s, int a, int b, int c) {}
        });

        buildChips(chips);
        pollThread.start();
        pollHandler = new android.os.Handler(pollThread.getLooper());
        pollHandler.postDelayed(poll, POLL_MS);

        // Debug entry: draw a bitmap and put it on the clipboard, so the image
        // capture path can be exercised without a gallery app.
        TextView imgBtn = new TextView(this);
        imgBtn.setText("复制测试图片");
        imgBtn.setTextColor(getResources().getColor(R.color.on_primary));
        imgBtn.setBackgroundColor(getResources().getColor(R.color.primary));
        int dp2 = (int) (14 * getResources().getDisplayMetrics().density);
        imgBtn.setPadding(dp2, (int) (6 * getResources().getDisplayMetrics().density),
                dp2, (int) (6 * getResources().getDisplayMetrics().density));
        LinearLayout.LayoutParams imgLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        imgLp.setMargins(dp2, dp2, dp2, 0);
        imgBtn.setLayoutParams(imgLp);
        imgBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                copyTestImage();
            }
        });
        LinearLayout root2 = (LinearLayout) findViewById(R.id.search).getParent();
        root2.addView(imgBtn, 2);

        // Devices entry: mirrors the sidebar's Devices item on desktop.
        TextView devicesBtn = new TextView(this);
        devicesBtn.setText(R.string.devices);
        devicesBtn.setTextColor(getResources().getColor(R.color.on_primary));
        devicesBtn.setBackgroundColor(getResources().getColor(R.color.primary));
        int dp = (int) (14 * getResources().getDisplayMetrics().density);
        devicesBtn.setPadding(dp, (int) (6 * getResources().getDisplayMetrics().density),
                dp, (int) (6 * getResources().getDisplayMetrics().density));
        LinearLayout.LayoutParams btnLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        btnLp.setMargins(dp, dp, dp, 0);
        devicesBtn.setLayoutParams(btnLp);
        devicesBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                startActivity(new Intent(MainActivity.this, DevicesActivity.class));
            }
        });
        LinearLayout root = (LinearLayout) findViewById(R.id.search).getParent();
        root.addView(devicesBtn, 1);
    }

    /** Draws a bitmap and puts it on the clipboard, then the poll picks it up. */
    private void copyTestImage() {
        int w = 320, h = 200;
        android.graphics.Bitmap bmp = android.graphics.Bitmap.createBitmap(w, h,
                android.graphics.Bitmap.Config.ARGB_8888);
        android.graphics.Canvas c = new android.graphics.Canvas(bmp);
        c.drawColor(android.graphics.Color.rgb(59, 130, 246));
        android.graphics.Paint p = new android.graphics.Paint();
        p.setColor(android.graphics.Color.rgb(251, 191, 36));
        c.drawRect(40, 40, 280, 160, p);
        p.setColor(android.graphics.Color.WHITE);
        c.drawCircle(160, 100, 40, p);

        // Stage it through the MediaStore so the clipboard gets a real URI,
        // which is what a copied picture from another app looks like.
        try {
            android.content.ContentValues v = new android.content.ContentValues();
            v.put(android.provider.MediaStore.Images.Media.DISPLAY_NAME, "mctest.png");
            v.put(android.provider.MediaStore.Images.Media.MIME_TYPE, "image/png");
            android.net.Uri uri = getContentResolver().insert(
                    android.provider.MediaStore.Images.Media.EXTERNAL_CONTENT_URI, v);
            if (uri != null) {
                java.io.OutputStream os = getContentResolver().openOutputStream(uri);
                bmp.compress(android.graphics.Bitmap.CompressFormat.PNG, 100, os);
                os.close();
                android.content.ClipData clip = android.content.ClipData.newRawUri(
                        "michaelclip", uri);
                android.content.ClipboardManager cm =
                        (android.content.ClipboardManager) getSystemService(CLIPBOARD_SERVICE);
                cm.setPrimaryClip(clip);
                Toast.makeText(this, R.string.sent, Toast.LENGTH_SHORT).show();
                return;
            }
        } catch (Exception ignored) {}
        // Fall back to the plain bitmap form.
        android.content.ClipData clip = android.content.ClipData.newIntent(
                "michaelclip", new Intent());
        android.content.ClipboardManager cm =
                (android.content.ClipboardManager) getSystemService(CLIPBOARD_SERVICE);
        cm.setPrimaryClip(clip);
    }

    private void buildChips(LinearLayout chips) {
        chips.removeAllViews();
        addChip(chips, getString(R.string.all_types), -1);
        int[] types = {PasteType.TEXT, PasteType.URL, PasteType.HTML,
                PasteType.FILE, PasteType.IMAGE, PasteType.RTF, PasteType.COLOR};
        for (final int t : types) {
            addChip(chips, getString(PasteType.resId(t)), t);
        }
    }

    private void addChip(LinearLayout chips, String label, final int type) {
        TextView chip = new TextView(this);
        chip.setText(label);
        chip.setTextSize(12);
        boolean selected = typeFilter == type;
        chip.setTextColor(getResources().getColor(
                selected ? R.color.on_primary_container : R.color.on_surface_variant));
        chip.setBackgroundResource(R.drawable.bg_chip);
        chip.setBackgroundColor(getResources().getColor(
                selected ? R.color.primary_container : R.color.surface_variant));
        int h = (int) (6 * getResources().getDisplayMetrics().density);
        int w = (int) (14 * getResources().getDisplayMetrics().density);
        chip.setPadding(w, h, w, h);
        chip.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                typeFilter = type;
                buildChips((LinearLayout) v.getParent());
                applyFilter();
            }
        });
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.setMargins(0, 0, w, 0);
        chips.addView(chip, lp);
    }

    /** Pulls the persisted list back into the adapter's source. */
    private void reloadFromStore() {
        all.clear();
        all.addAll(PasteStore.get(this).all());
    }

    private final PasteStore.Listener storeListener = new PasteStore.Listener() {
        @Override
        public void onPasteStoreChanged() {
            reloadFromStore();
            applyFilter();
        }
    };

    private void applyFilter() {
        all.clear();
        all.addAll(PasteStore.get(this).all());
        shown.clear();
        String q = search.getText().toString().toLowerCase(Locale.US).trim();
        for (PasteData d : all) {
            if (typeFilter != -1 && d.pasteType != typeFilter) continue;
            if (q.length() > 0) {
                String hay = (d.item == null ? "" : d.item.preview()).toLowerCase(Locale.US);
                if (!hay.contains(q)) continue;
            }
            shown.add(d);
        }
        adapter.notifyDataSetChanged();
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        handler.removeCallbacks(poll);
        PasteStore.get(this).removeListener(storeListener);
        pollThread.quit();
        // The sync server and mDNS advertisement stay up: they are owned by
        // SyncService / BonjourService, not by this Activity.
    }

    /** Row view, mirrors SidePasteItemViewKt. */
    private static final class PasteAdapter extends BaseAdapter {
        private final MainActivity act;
        private final List<PasteData> data;

        PasteAdapter(MainActivity a, List<PasteData> d) {
            this.act = a;
            this.data = d;
        }

        @Override
        public int getCount() {
            return data.size();
        }

        @Override
        public PasteData getItem(int position) {
            return data.get(position);
        }

        @Override
        public long getItemId(int position) {
            return position;
        }

        @Override
        public View getView(int position, View convertView, ViewGroup parent) {
            final PasteData d = getItem(position);
            float dens = act.getResources().getDisplayMetrics().density;
            int pad = (int) (14 * dens);

            LinearLayout row = new LinearLayout(act);
            row.setOrientation(LinearLayout.HORIZONTAL);
            row.setPadding(pad, pad, pad, pad);
            row.setGravity(Gravity.CENTER_VERTICAL);
            row.setBackgroundColor(act.getResources().getColor(R.color.background));

            // Type icon box, or the real thumbnail for image pastes.
            int box = (int) (32 * dens);
            LinearLayout.LayoutParams iconLp = new LinearLayout.LayoutParams(box, box);
            iconLp.setMargins(0, 0, pad, 0);

            android.widget.ImageView thumb = null;
            if (d.item != null && d.item.isImage() && d.item.relativePath != null) {
                java.io.File images = com.michaelqiu.clip.core.AppPaths.images();
                java.io.File f = images == null ? null
                        : new java.io.File(images, d.item.relativePath);
                if (f != null && f.exists()) {
                    android.graphics.Bitmap bmp = com.michaelqiu.clip.core.Thumbnails.decode(f, box);
                    if (bmp != null) {
                        thumb = new android.widget.ImageView(act);
                        thumb.setScaleType(android.widget.ImageView.ScaleType.CENTER_CROP);
                        thumb.setImageBitmap(bmp);
                    }
                }
            }

            if (thumb != null) {
                row.addView(thumb, iconLp);
            } else {
                TextView icon = new TextView(act);
                icon.setGravity(Gravity.CENTER);
                String label = act.getString(PasteType.resId(d.pasteType));
                icon.setText(label.isEmpty() ? "?" : label.substring(0, 1));
                icon.setTextColor(act.getResources().getColor(PasteType.iconFg(d.pasteType)));
                icon.setBackgroundColor(act.getResources().getColor(PasteType.iconBg(d.pasteType)));
                row.addView(icon, iconLp);
            }

            // Title + meta
            LinearLayout texts = new LinearLayout(act);
            texts.setOrientation(LinearLayout.VERTICAL);
            LinearLayout.LayoutParams textLp = new LinearLayout.LayoutParams(
                    0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f);
            row.addView(texts, textLp);

            TextView title = new TextView(act);
            title.setText(d.item == null ? "" : d.item.preview());
            title.setTextColor(act.getResources().getColor(R.color.on_surface));
            title.setTextSize(16);
            title.setMaxLines(2);
            texts.addView(title);

            TextView meta = new TextView(act);
            String src = (d.source == null || d.source.isEmpty())
                    ? act.getString(R.string.unknown_source) : d.source;
            meta.setText(src + " · " + act.getString(PasteType.resId(d.pasteType))
                    + " · " + d.size + " B");
            meta.setTextColor(act.getResources().getColor(R.color.on_surface_variant));
            meta.setTextSize(12);
            texts.addView(meta);

            return row;
        }
    }
}
