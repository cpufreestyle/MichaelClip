package com.michaelqiu.clip.input;

import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.res.Configuration;
import android.content.Intent;
import android.inputmethodservice.InputMethodService;
import android.text.Editable;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;
import android.widget.AdapterView;
import android.widget.BaseAdapter;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.TextView;
import android.widget.Toast;

import com.michaelqiu.clip.R;
import com.michaelqiu.clip.core.AppPaths;
import com.michaelqiu.clip.core.PasteData;
import com.michaelqiu.clip.core.PasteStore;
import com.michaelqiu.clip.core.PasteType;

import java.io.File;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/**
 * Clipboard-picking IME, mirrors com.crosspaste.input.KeyboardService: shows
 * the paste history inside any input field and commits the chosen entry.
 * Text is inserted with commitText; images and files are put on the system
 * clipboard so the target app's own paste action can pick them up.
 */
public class ClipboardKeyboardService extends InputMethodService {
    private final List<PasteData> history = new ArrayList<PasteData>();
    private final List<PasteData> shown = new ArrayList<PasteData>();
    private final List<PasteData> recent = new ArrayList<PasteData>();
    private final List<PasteData> favorites = new ArrayList<PasteData>();
    private PasteAdapter adapter;
    private String query = "";
    private int typeFilter = -1;
    private LinearLayout root;
    private LinearLayout chipRow;
    private LinearLayout previewCard;
    private TextView previewText;
    private TextView previewMeta;
    private TextView previewEmpty;
    private TextView tabClip;
    private TextView tabRecent;
    private TextView tabFav;
    private ListView list;
    private int previewIndex = 0;
    private int activeTab = 0; // 0=history, 1=recent, 2=favorites
    private EditText search;
    private float dens;
    private android.content.ClipboardManager clipMgr;
    private com.michaelqiu.clip.core.ClipboardStore clipStore;
    private android.speech.SpeechRecognizer recognizer;
    private final ClipboardManager.OnPrimaryClipChangedListener clipListener =
            new ClipboardManager.OnPrimaryClipChangedListener() {
                @Override
                public void onPrimaryClipChanged() {
                    recordIfChanged();
                    reload();
                }
            };

    @Override
    public void onCreate() {
        super.onCreate();
        clipMgr = (ClipboardManager) getSystemService(CLIPBOARD_SERVICE);
        clipStore = com.michaelqiu.clip.core.ClipboardStore.get(this);
        // Catch-up: record a clip that changed while no MichaelClip process
        // was alive; lastHash is persisted across restarts.
        recordIfChanged();
        clipMgr.addPrimaryClipChangedListener(clipListener);
    }

    /** Stores the current clipboard content when it differs from last seen. */
    private void recordIfChanged() {
        com.michaelqiu.clip.core.PasteItem item =
                clipStore.hasChanged() ? clipStore.current() : null;
        if (item == null) return;
        com.michaelqiu.clip.core.PasteData fresh =
                new com.michaelqiu.clip.core.PasteData(
                        System.currentTimeMillis(), item, item.type());
        fresh.appInstanceId =
                com.michaelqiu.clip.core.DeviceIdentity.appInstanceId();
        fresh.source = "Android";
        fresh.createTime = fresh.id;
        com.michaelqiu.clip.core.PasteStore.get(this).add(fresh);
    }

    @Override
    public void onDestroy() {
        if (clipMgr != null) clipMgr.removePrimaryClipChangedListener(clipListener);
        if (recognizer != null) {
            recognizer.destroy();
            recognizer = null;
        }
        super.onDestroy();
    }

    @Override
    public View onCreateInputView() {
        if (root == null) {
            buildUi();
        }
        applyAdaptiveHeight();
        reload();
        return root;
    }

    @Override
    public void onStartInputView(EditorInfo info, boolean restarting) {
        super.onStartInputView(info, restarting);
        reload();
    }

    private void reload() {
        history.clear();
        history.addAll(PasteStore.get(this).all());
        recent.clear();
        for (int i = 0; i < Math.min(history.size(), 8); i++) {
            recent.add(history.get(i));
        }
        favorites.clear();
        for (PasteData d : history) {
            if (d.favorite) favorites.add(d);
        }
        if (previewIndex >= history.size()) previewIndex = 0;
        applyFilter();
        updatePreview();
    }

    @Override
    public void onConfigurationChanged(Configuration newConfig) {
        super.onConfigurationChanged(newConfig);
        // Split-screen drags and rotations resize the IME window; recompute
        // the height so the history list never gets squeezed to one row.
        applyAdaptiveHeight();
    }

    /** Keyboard takes ~45% of the window height, clamped to 220-420dp. */
    private void applyAdaptiveHeight() {
        if (root == null || dens <= 0) return;
        int screenH = getResources().getConfiguration().screenHeightDp;
        int h = (int) (Math.max(220, Math.min(420, screenH * 0.45f)) * dens);
        root.setLayoutParams(new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, h));
    }

    private void buildUi() {
        dens = getResources().getDisplayMetrics().density;
        int pad8 = (int) (8 * dens);
        int pad12 = (int) (12 * dens);

        root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(color(R.color.background));

        LinearLayout topBar = new LinearLayout(this);
        topBar.setOrientation(LinearLayout.HORIZONTAL);
        topBar.setGravity(Gravity.CENTER_VERTICAL);
        topBar.setPadding(pad8, pad8, pad8, 0);
        root.addView(topBar);

        search = new EditText(this);
        search.setHint(R.string.search_pasteboard);
        search.setTextSize(14);
        search.setTextColor(color(R.color.on_surface));
        search.setHintTextColor(color(R.color.on_surface_variant));
        search.setBackgroundResource(R.drawable.bg_search);
        search.setPadding(pad12, pad8, pad12, pad8);
        search.setMaxLines(1);
        search.setImeOptions(EditorInfo.IME_FLAG_NO_EXTRACT_UI);
        search.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int a, int b, int c) {}
            @Override public void onTextChanged(CharSequence s, int a, int b, int c) {}
            @Override
            public void afterTextChanged(Editable s) {
                query = s.toString();
                applyFilter();
            }
        });
        topBar.addView(search, new LinearLayout.LayoutParams(
                0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));

        TextView voiceBtn = new TextView(this);
        voiceBtn.setText("🎤");
        voiceBtn.setTextSize(18);
        voiceBtn.setGravity(Gravity.CENTER);
        voiceBtn.setContentDescription(getString(R.string.keyboard_voice_search));
        voiceBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) { startVoiceSearch(); }
        });
        LinearLayout.LayoutParams voiceLp = new LinearLayout.LayoutParams(
                (int) (40 * dens), (int) (40 * dens));
        voiceLp.setMargins(pad8, 0, 0, 0);
        topBar.addView(voiceBtn, voiceLp);

        ImageView openApp = new ImageView(this);
        openApp.setImageResource(R.mipmap.ic_launcher);
        openApp.setScaleType(ImageView.ScaleType.CENTER_INSIDE);
        openApp.setPadding(pad8, pad8, pad8, pad8);
        openApp.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                Intent it = new Intent(ClipboardKeyboardService.this,
                        com.michaelqiu.clip.ui.MainActivity.class);
                it.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
                startActivity(it);
            }
        });
        LinearLayout.LayoutParams btnLp = new LinearLayout.LayoutParams(
                (int) (40 * dens), (int) (40 * dens));
        btnLp.setMargins(pad8, 0, 0, 0);
        topBar.addView(openApp, btnLp);

        // "Latest clipboard" preview card, mirrors the CrossPaste keyboard:
        // newest entry shown large, prev/next pages through the history,
        // tapping the text inserts it directly.
        previewCard = new LinearLayout(this);
        previewCard.setOrientation(LinearLayout.VERTICAL);
        previewCard.setBackgroundResource(R.drawable.bg_card);
        int cpad = (int) (10 * dens);
        previewCard.setPadding(cpad, cpad, cpad, cpad);
        LinearLayout previewHead = new LinearLayout(this);
        previewHead.setOrientation(LinearLayout.HORIZONTAL);
        previewHead.setGravity(Gravity.CENTER_VERTICAL);
        previewCard.addView(previewHead, new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT));
        TextView previewTitle = new TextView(this);
        previewTitle.setText(R.string.keyboard_latest_title);
        previewTitle.setTextSize(12);
        previewTitle.setTextColor(color(R.color.on_surface_variant));
        previewHead.addView(previewTitle, new LinearLayout.LayoutParams(
                0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));
        previewHead.addView(smallButton(getString(R.string.keyboard_prev),
                new View.OnClickListener() {
                    @Override public void onClick(View v) {
                        if (history.isEmpty()) return;
                        previewIndex = (previewIndex + 1) % history.size();
                        updatePreview();
                    }
                }));
        previewHead.addView(smallButton(getString(R.string.keyboard_next),
                new View.OnClickListener() {
                    @Override public void onClick(View v) {
                        if (history.isEmpty()) return;
                        previewIndex = (previewIndex - 1 + history.size())
                                % history.size();
                        updatePreview();
                    }
                }));
        previewText = new TextView(this);
        previewText.setTextSize(15);
        previewText.setTextColor(color(R.color.on_surface));
        previewText.setMaxLines(2);
        previewText.setEllipsize(android.text.TextUtils.TruncateAt.END);
        previewText.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                if (!history.isEmpty()) commitHistory(history.get(previewIndex));
            }
        });
        LinearLayout.LayoutParams previewTextLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT);
        previewTextLp.setMargins(0, (int) (6 * dens), 0, 0);
        previewCard.addView(previewText, previewTextLp);
        previewMeta = new TextView(this);
        previewMeta.setTextSize(11);
        previewMeta.setTextColor(color(R.color.on_surface_variant));
        LinearLayout.LayoutParams previewMetaLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT);
        previewMetaLp.setMargins(0, (int) (2 * dens), 0, 0);
        previewCard.addView(previewMeta, previewMetaLp);
        previewEmpty = new TextView(this);
        previewEmpty.setText(R.string.keyboard_no_content);
        previewEmpty.setTextSize(13);
        previewEmpty.setTextColor(color(R.color.on_surface_variant));
        previewCard.addView(previewEmpty, new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT));
        LinearLayout.LayoutParams cardLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT);
        cardLp.setMargins(pad8, pad8, pad8, 0);
        root.addView(previewCard, cardLp);

        tabClip = tabButton(getString(R.string.keyboard_tab_clipboard), 0);
        tabRecent = tabButton(getString(R.string.keyboard_tab_recent), 1);
        tabFav = tabButton(getString(R.string.keyboard_tab_favorites), 2);

        // Chips scroll horizontally: in a narrow IME window the last chips
        // would otherwise wrap and squeeze their labels vertically.
        android.widget.HorizontalScrollView chipScroll =
                new android.widget.HorizontalScrollView(this);
        chipScroll.setHorizontalScrollBarEnabled(false);
        chipRow = new LinearLayout(this);
        chipRow.setOrientation(LinearLayout.HORIZONTAL);
        chipRow.setPadding(pad8, pad8, pad8, 0);
        chipScroll.addView(chipRow, new ViewGroup.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT));
        root.addView(chipScroll, new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT));

        list = new ListView(this);
        list.setDivider(null);
        list.setBackgroundColor(color(R.color.background));
        adapter = new PasteAdapter();
        list.setAdapter(adapter);
        list.setOnItemClickListener(new AdapterView.OnItemClickListener() {
            @Override
            public void onItemClick(AdapterView<?> parent, View view, int position, long id) {
                commitHistory(shown.get(position));
            }
        });
        list.setOnItemLongClickListener(new AdapterView.OnItemLongClickListener() {
            @Override
            public boolean onItemLongClick(AdapterView<?> parent, View view,
                                           int position, long id) {
                PasteData d = shown.get(position);
                d.favorite = !d.favorite;
                PasteStore.get(ClipboardKeyboardService.this).update(d);
                reload();
                return true;
            }
        });
        root.addView(list, new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f));

        root.addView(buildTabBar());
        root.addView(buildKeyBar());

        buildChips();
        refreshTabs();
        updatePreview();
    }

    private TextView smallButton(String label, View.OnClickListener l) {
        TextView b = new TextView(this);
        b.setText(label);
        b.setTextSize(11);
        b.setGravity(Gravity.CENTER);
        b.setTextColor(color(R.color.primary));
        b.setBackgroundResource(R.drawable.bg_chip);
        b.setBackgroundColor(color(R.color.surface_container));
        int h = (int) (2 * dens);
        int w = (int) (8 * dens);
        b.setPadding(w, h, w, h);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT,
                (int) (24 * dens));
        lp.setMargins((int) (4 * dens), 0, 0, 0);
        b.setLayoutParams(lp);
        b.setOnClickListener(l);
        return b;
    }

    private TextView tabButton(String label, final int which) {
        TextView b = new TextView(this);
        b.setText(label);
        b.setTextSize(13);
        b.setGravity(Gravity.CENTER);
        b.setTextColor(color(R.color.on_surface_variant));
        b.setBackgroundResource(R.drawable.bg_chip);
        b.setBackgroundColor(color(R.color.surface_container));
        int h = (int) (8 * dens);
        b.setPadding((int) (14 * dens), h, (int) (14 * dens), h);
        b.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                activeTab = which;
                refreshTabs();
                applyFilter();
            }
        });
        return b;
    }

    private void refreshTabs() {
        tabClip.setTextColor(color(activeTab == 0
                ? R.color.on_primary_container : R.color.on_surface_variant));
        tabClip.setBackgroundColor(color(activeTab == 0
                ? R.color.primary_container : R.color.surface_container));
        tabRecent.setTextColor(color(activeTab == 1
                ? R.color.on_primary_container : R.color.on_surface_variant));
        tabRecent.setBackgroundColor(color(activeTab == 1
                ? R.color.primary_container : R.color.surface_container));
        tabFav.setTextColor(color(activeTab == 2
                ? R.color.on_primary_container : R.color.on_surface_variant));
        tabFav.setBackgroundColor(color(activeTab == 2
                ? R.color.primary_container : R.color.surface_container));
    }

    private LinearLayout buildTabBar() {
        LinearLayout bar = new LinearLayout(root.getContext());
        bar.setOrientation(LinearLayout.HORIZONTAL);
        bar.setGravity(Gravity.CENTER);
        bar.setBackgroundColor(color(R.color.surface_container));
        int pad = (int) (4 * dens);
        bar.setPadding(pad, pad, pad, 0);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT,
                LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.setMargins((int) (4 * dens), 0, (int) (4 * dens), 0);
        bar.addView(tabClip, lp);
        bar.addView(tabRecent, lp);
        bar.addView(tabFav, lp);
        return bar;
    }

    /** System speech recognizer fills the search box, mirrors the
     *  CrossPaste keyboard's voice entry. */
    private void startVoiceSearch() {
        // In-process recognizer: InputMethodService has no
        // startActivityForResult, so the intent-dialog route is unusable.
        if (!android.speech.SpeechRecognizer.isRecognitionAvailable(this)) {
            toast(R.string.keyboard_voice_unavailable);
            return;
        }
        if (recognizer == null) {
            recognizer = android.speech.SpeechRecognizer
                    .createSpeechRecognizer(this);
            recognizer.setRecognitionListener(new android.speech.RecognitionListener() {
                @Override public void onReadyForSpeech(android.os.Bundle p) {}
                @Override public void onBeginningOfSpeech() {}
                @Override public void onRmsChanged(float r) {}
                @Override public void onBufferReceived(byte[] b) {}
                @Override public void onEndOfSpeech() {}
                @Override public void onPartialResults(android.os.Bundle p) {}
                @Override public void onEvent(int e, android.os.Bundle p) {}
                @Override
                public void onError(int error) {
                    toast(R.string.keyboard_voice_failed);
                }
                @Override
                public void onResults(android.os.Bundle results) {
                    java.util.ArrayList<String> list = results.getStringArrayList(
                            android.speech.SpeechRecognizer.RESULTS_RECOGNITION);
                    if (list != null && !list.isEmpty()
                            && list.get(0) != null && !list.get(0).isEmpty()) {
                        search.setText(list.get(0));
                    } else {
                        toast(R.string.keyboard_voice_failed);
                    }
                }
            });
        }
        Intent it = new Intent(android.speech.RecognizerIntent.ACTION_RECOGNIZE_SPEECH);
        it.putExtra(android.speech.RecognizerIntent.EXTRA_LANGUAGE_MODEL,
                android.speech.RecognizerIntent.LANGUAGE_MODEL_FREE_FORM);
        it.putExtra(android.speech.RecognizerIntent.EXTRA_MAX_RESULTS, 1);
        recognizer.startListening(it);
    }

    /** Past-minute/hour/day relative time, matches CrossPaste wording. */
    private static String relativeTime(long then) {
        long diff = System.currentTimeMillis() - then;
        long min = diff / 60000;
        if (min < 1) return "刚刚";
        if (min < 60) return min + "分钟";
        long hr = min / 60;
        if (hr < 24) return hr + "小时";
        return (hr / 24) + "天";
    }

    private void updatePreview() {
        if (previewText == null) return;
        boolean empty = history.isEmpty();
        previewEmpty.setVisibility(empty ? View.VISIBLE : View.GONE);
        previewText.setVisibility(empty ? View.GONE : View.VISIBLE);
        previewMeta.setVisibility(empty ? View.GONE : View.VISIBLE);
        if (empty) return;
        PasteData d = history.get(previewIndex);
        previewText.setText(previewOrPlaceholder(d));
        String src = (d.source == null || d.source.isEmpty())
                ? getString(R.string.this_device) : d.source;
        previewMeta.setText(src + " · " + relativeTime(d.createTime));
    }

    /** Minimal key bar, mirrors CrossPaste keyboard's delete/enter actions. */
    private View buildKeyBar() {
        LinearLayout bar = new LinearLayout(this);
        bar.setOrientation(LinearLayout.HORIZONTAL);
        bar.setGravity(Gravity.CENTER);
        bar.setBackgroundColor(color(R.color.surface_container));
        int pad = (int) (10 * dens);
        bar.setPadding(pad, pad, pad, pad);

        bar.addView(keyButton("切键盘", new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                android.view.inputmethod.InputMethodManager imm =
                        (android.view.inputmethod.InputMethodManager)
                                getSystemService(INPUT_METHOD_SERVICE);
                if (imm != null) imm.showInputMethodPicker();
            }
        }));
        bar.addView(keyButton("空格", new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                InputConnection ic = getCurrentInputConnection();
                if (ic != null) ic.commitText(" ", 1);
            }
        }));
        bar.addView(keyButton("⌫", new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                InputConnection ic = getCurrentInputConnection();
                if (ic == null) return;
                if (!ic.deleteSurroundingText(1, 0)) {
                    ic.sendKeyEvent(new android.view.KeyEvent(
                            android.view.KeyEvent.ACTION_DOWN,
                            android.view.KeyEvent.KEYCODE_DEL));
                }
            }
        }));
        bar.addView(keyButton("回车", new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                InputConnection ic = getCurrentInputConnection();
                if (ic == null) return;
                EditorInfo info = getCurrentInputEditorInfo();
                int opts = info == null ? 0 : info.imeOptions;
                if ((opts & EditorInfo.IME_FLAG_NO_ENTER_ACTION) != 0) {
                    ic.commitText("\n", 1);
                } else {
                    ic.performEditorAction(opts & EditorInfo.IME_MASK_ACTION);
                }
            }
        }));
        return bar;
    }

    private TextView keyButton(String label, View.OnClickListener l) {
        TextView b = new TextView(this);
        b.setText(label);
        b.setTextSize(14);
        b.setGravity(Gravity.CENTER);
        b.setTextColor(color(R.color.on_surface));
        b.setBackgroundResource(R.drawable.bg_chip);
        b.setBackgroundColor(color(R.color.surface_container_highest));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                0, (int) (44 * dens), 1f);
        lp.setMargins((int) (4 * dens), 0, (int) (4 * dens), 0);
        b.setLayoutParams(lp);
        b.setOnClickListener(l);
        return b;
    }

    private int color(int resId) {
        return getResources().getColor(resId);
    }

    private void buildChips() {
        chipRow.removeAllViews();
        addChip(getString(R.string.all_types), -1);
        int[] types = {PasteType.TEXT, PasteType.URL, PasteType.HTML,
                PasteType.FILE, PasteType.IMAGE, PasteType.RTF, PasteType.COLOR};
        for (int t : types) {
            addChip(getString(PasteType.resId(t)), t);
        }
    }

    private void addChip(String label, final int t) {
        TextView chip = new TextView(this);
        chip.setText(label);
        chip.setTextSize(12);
        boolean sel = typeFilter == t;
        chip.setTextColor(color(sel ? R.color.on_primary_container
                : R.color.on_surface_variant));
        chip.setBackgroundResource(R.drawable.bg_chip);
        chip.setBackgroundColor(color(sel ? R.color.primary_container
                : R.color.surface_variant));
        int h = (int) (6 * dens);
        int w = (int) (14 * dens);
        chip.setPadding(w, h, w, h);
        chip.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                typeFilter = t;
                buildChips();
                applyFilter();
            }
        });
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT,
                LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.setMargins(0, 0, w, 0);
        chipRow.addView(chip, lp);
    }

    private void applyFilter() {
        shown.clear();
        String q = query.toLowerCase(Locale.US).trim();
        List<PasteData> source = activeTab == 1 ? recent
                : activeTab == 2 ? favorites : history;
        for (PasteData d : source) {
            if (typeFilter != -1 && d.pasteType != typeFilter) continue;
            if (q.length() > 0) {
                String hay = (d.item == null ? "" : d.item.preview())
                        .toLowerCase(Locale.US);
                if (!hay.contains(q)) continue;
            }
            shown.add(d);
        }
        if (adapter != null) adapter.notifyDataSetChanged();
    }

    private String emptyHint() {
        switch (activeTab) {
            case 1: return getString(R.string.keyboard_recent_hint);
            case 2: return getString(R.string.keyboard_favorites_hint);
            default: return getString(R.string.keyboard_empty_hint);
        }
    }

    private void commitHistory(PasteData d) {
        if (d == null || d.item == null) return;
        int type = d.pasteType;
        if (type == PasteType.IMAGE || type == PasteType.FILE) {
            File images = AppPaths.images();
            File f = (d.item.relativePath == null || images == null) ? null
                    : new File(images, d.item.relativePath);
            if (f == null || !f.exists()) {
                toast(R.string.nothing_to_send);
                return;
            }
            ClipboardManager cm = (ClipboardManager) getSystemService(CLIPBOARD_SERVICE);
            if (f.isDirectory()) {
                cm.setPrimaryClip(ClipData.newUri(getContentResolver(),
                        "clip", android.net.Uri.fromFile(f)));
            } else {
                cm.setPrimaryClip(ClipData.newUri(getContentResolver(),
                        "clip", android.net.Uri.fromFile(f)));
            }
            toast(R.string.keyboard_copied_to_clipboard);
            return;
        }
        String s = d.item.preview();
        if (s == null || s.isEmpty()) {
            toast(R.string.nothing_to_send);
            return;
        }
        InputConnection ic = getCurrentInputConnection();
        if (ic == null) {
            requestHideSelf(0);
            return;
        }
        ic.commitText(s, 1);
        toast(R.string.sent);
        requestHideSelf(0);
    }

    private void toast(int resId) {
        Toast.makeText(this, resId, Toast.LENGTH_SHORT).show();
    }

    private static String previewOrPlaceholder(PasteData d) {
        String s = d.item == null ? "" : d.item.preview();
        return (s == null || s.isEmpty()) ? "(空)" : s;
    }

    private final class PasteAdapter extends BaseAdapter {
        @Override public int getCount() { return Math.max(1, shown.size()); }
        @Override public PasteData getItem(int position) { return shown.get(position); }
        @Override public long getItemId(int position) { return position; }

        @Override
        public View getView(int position, View convertView, ViewGroup parent) {
            if (shown.isEmpty()) {
                TextView empty = new TextView(ClipboardKeyboardService.this);
                empty.setText(emptyHint());
                empty.setTextSize(13);
                empty.setTextColor(color(R.color.on_surface_variant));
                int epad = (int) (20 * dens);
                empty.setPadding(epad, epad, epad, epad);
                empty.setGravity(Gravity.CENTER);
                return empty;
            }
            final PasteData d = getItem(position);
            int pad = (int) (12 * dens);

            LinearLayout row = new LinearLayout(ClipboardKeyboardService.this);
            row.setOrientation(LinearLayout.HORIZONTAL);
            row.setPadding(pad, pad, pad, pad);
            row.setGravity(Gravity.CENTER_VERTICAL);
            row.setBackgroundColor(color(R.color.background));

            int box = (int) (32 * dens);
            LinearLayout.LayoutParams iconLp = new LinearLayout.LayoutParams(box, box);
            iconLp.setMargins(0, 0, pad, 0);

            android.widget.ImageView thumb = null;
            if (d.item != null && d.item.isImage() && d.item.relativePath != null) {
                java.io.File images = AppPaths.images();
                java.io.File f = images == null ? null
                        : new java.io.File(images, d.item.relativePath);
                if (f != null && f.exists()) {
                    android.graphics.Bitmap bmp = com.michaelqiu.clip.core.Thumbnails.decode(f, box);
                    if (bmp != null) {
                        thumb = new android.widget.ImageView(ClipboardKeyboardService.this);
                        thumb.setScaleType(android.widget.ImageView.ScaleType.CENTER_CROP);
                        thumb.setImageBitmap(bmp);
                    }
                }
            }
            if (thumb != null) {
                row.addView(thumb, iconLp);
            } else {
                TextView icon = new TextView(ClipboardKeyboardService.this);
                icon.setGravity(Gravity.CENTER);
                String label = getString(PasteType.resId(d.pasteType));
                icon.setText(label.isEmpty() ? "?" : label.substring(0, 1));
                icon.setTextColor(color(PasteType.iconFg(d.pasteType)));
                icon.setBackgroundColor(color(PasteType.iconBg(d.pasteType)));
                row.addView(icon, iconLp);
            }

            LinearLayout texts = new LinearLayout(ClipboardKeyboardService.this);
            texts.setOrientation(LinearLayout.VERTICAL);
            LinearLayout.LayoutParams textLp = new LinearLayout.LayoutParams(
                    0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f);
            row.addView(texts, textLp);

            TextView title = new TextView(ClipboardKeyboardService.this);
            title.setText(d.favorite ? "★ " + previewOrPlaceholder(d)
                    : previewOrPlaceholder(d));
            title.setTextColor(color(R.color.on_surface));
            title.setTextSize(14);
            title.setMaxLines(2);
            title.setEllipsize(android.text.TextUtils.TruncateAt.END);
            texts.addView(title);

            TextView meta = new TextView(ClipboardKeyboardService.this);
            String src = (d.source == null || d.source.isEmpty())
                    ? getString(R.string.unknown_source) : d.source;
            meta.setText(src + " · " + getString(PasteType.resId(d.pasteType))
                    + " · " + relativeTime(d.createTime));
            meta.setTextColor(color(R.color.on_surface_variant));
            meta.setTextSize(11);
            texts.addView(meta);

            return row;
        }
    }
}
