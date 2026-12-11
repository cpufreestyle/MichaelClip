package com.michaelqiu.clip.ui;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.Editable;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.BaseAdapter;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.TextView;
import android.widget.Toast;
import java.util.ArrayList;
import java.util.List;
import com.michaelqiu.clip.R;
import com.michaelqiu.clip.core.BonjourDiscovery;
import com.michaelqiu.clip.core.BroadcastDiscovery;
import com.michaelqiu.clip.core.ClipboardStore;
import com.michaelqiu.clip.core.DeviceIdentity;
import com.michaelqiu.clip.core.PairingClient;
import com.michaelqiu.clip.core.PairingCode;
import com.michaelqiu.clip.core.PasteData;
import com.michaelqiu.clip.core.PasteItem;
import com.michaelqiu.clip.core.KnownPeers;
import com.michaelqiu.clip.core.Peer;
import com.michaelqiu.clip.core.SyncClient;
import com.michaelqiu.clip.core.SyncServer;


/**
 * Devices screen, mirrors com.crosspaste.ui.devices.DevicesContentViewKt.
 * Lists the peers found over mDNS and offers pairing plus paste push.
 */
public final class DevicesActivity extends Activity implements BonjourDiscovery.Listener {
    /** NsdManager can be dead on some OEM builds; UDP broadcast covers that case. */
    private BroadcastDiscovery broadcast;
    private BonjourDiscovery discovery;
    /** The device the user tapped, and the target of the pairing row. */
    private BonjourDiscovery.DiscoveredDevice selected;
    /** Keeps the pairing code across keyboard and layout redraws. */
    private String typedCode = "";
    /** Bound once so the submit handler can read the current text. */
    private EditText codeInput;
    /** Latest discovery result, kept so the list can be rebuilt. */
    private List<BonjourDiscovery.DiscoveredDevice> discoveredCache =
            new ArrayList<BonjourDiscovery.DiscoveredDevice>();
    private final List<BonjourDiscovery.DiscoveredDevice> devices =
            new ArrayList<BonjourDiscovery.DiscoveredDevice>();
    private DeviceAdapter adapter;
    private final Handler main = new Handler(Looper.getMainLooper());

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        setContentView(R.layout.activity_devices);

        ListView list = (ListView) findViewById(R.id.device_list);
        adapter = new DeviceAdapter();
        list.setAdapter(adapter);
        // No setEmptyView: the list itself carries the "nothing found" state,
        // because a remembered peer still belongs in the list when discovery
        // finds nothing.

        // Started in onStart: a reused Activity does not re-run onCreate.
        discovery = new BonjourDiscovery(this, this);
        bindPairingPanel();
    }

    /** Show this device's own pairing code and let the user rotate it. */
    private void bindPairingPanel() {
        final TextView code = (TextView) findViewById(R.id.pairing_code);
        final TextView rotate = (TextView) findViewById(R.id.rotate_code);
        code.setText(PairingCode.get().current());
        rotate.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                code.setText(PairingCode.get().rotate());
            }
        });
        bindPairingInput();
    }

    /** Wires the fixed pairing row that sits above the device list. */
    private void bindPairingInput() {
        final EditText input = (EditText) findViewById(R.id.pair_code_input);
        codeInput = input;
        codeInput.addTextChangedListener(new TextWatcher() {
            @Override
            public void beforeTextChanged(CharSequence s, int a, int b, int c) {}
            @Override
            public void onTextChanged(CharSequence s, int a, int b, int c) {
                typedCode = s.toString();
            }
            @Override
            public void afterTextChanged(Editable s) {}
        });
        if (!typedCode.isEmpty() && codeInput.getText().length() == 0) {
            codeInput.setText(typedCode);
            codeInput.setSelection(typedCode.length());
        }
        Button submit = (Button) findViewById(R.id.pair_submit);
        submit.setClickable(true);
        submit.setFocusable(true);
        submit.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                submitPairing();
            }
        });
    }

    /** Sends the typed code to the selected device. */
    private void submitPairing() {
        // Read the field live: the view may have been redrawn since it was bound.
        final EditText input = codeInput;
        if (input == null) {
            android.util.Log.w("PairingUI", "code input not bound");
            return;
        }
        String live = input.getText().toString().trim();
        if (live.length() != 6 && typedCode.length() == 6) {
            live = typedCode;
        }
        if (selected == null) {
            android.util.Log.w("PairingUI", "no device selected yet");
            Toast.makeText(this, R.string.select_device_first, Toast.LENGTH_SHORT).show();
            return;
        }
        final String token = live;
        if (token.length() != 6) {
            android.util.Log.w("PairingUI", "code length " + token.length());
            Toast.makeText(this, R.string.pairing_code_hint, Toast.LENGTH_SHORT).show();
            return;
        }
        android.util.Log.i("PairingUI", "pairing with " + selected.deviceName
                + " at " + selected.host + ":" + selected.port);
        final String host = selected.host;
        final int port = selected.port;
        new Thread(new Runnable() {
            @Override
            public void run() {
                final String result = PairingClient.get().trust(host, port, token);
                // A null result is a transport failure; an "error:" prefix is a
                // rejection from the peer. Anything else is the success body.
                final boolean paired = result != null && !result.startsWith("error:");
                final String[] tokenHolder = { "" };
                if (paired) {
                    try {
                        tokenHolder[0] =
                                new org.json.JSONObject(result).optString("token", "");
                    } catch (Exception ignored) {}
                }
                if (paired) {
                    // The app instance id is what the relay compares against,
                    // so a device keyed by address alone would never be
                    // excluded as the origin of its own paste.
                    String peerAppId = selected.appInstanceId == null ? "" : selected.appInstanceId;
                    // Key the row by the peer's device id. The broadcast
                    // fallback reports the device name as its id, which is
                    // not stable, so fall back to the app instance id and only
                    // then to the address. A row keyed by address cannot be
                    // matched again once the peer moves.
                    String rowId = peerAppId;
                    String discoveredId = selected.deviceId;
                    if (discoveredId != null && !discoveredId.isEmpty()
                            && !discoveredId.equals(host)
                            && !discoveredId.equals(selected.deviceName)) {
                        rowId = discoveredId;
                    }
                    if (rowId == null || rowId.isEmpty()) rowId = host;
                    KnownPeers.record(DevicesActivity.this, rowId, host, port,
                            peerAppId, tokenHolder[0]);
                }
                main.post(new Runnable() {
                    @Override
                    public void run() {
                        Toast.makeText(DevicesActivity.this,
                                result == null ? "pair failed"
                                        : result.startsWith("error:") ? result.substring(6)
                                        : tokenHolder[0].isEmpty()
                                                ? "paired, but no token"
                                        : "paired",
                                Toast.LENGTH_LONG).show();
                    }
                });
            }
        }, "pair-submit").start();
    }

    /** Highlights the selected card so the user sees what they are pairing with. */
    private void refreshSelection() {
        adapter.notifyDataSetChanged();
    }

    /** Fold broadcast results into the same list the adapter renders. */
    private void mergeBroadcast(final List<BroadcastDiscovery.DiscoveredDevice> list) {
        // Fold the broadcast results into the same cache the mDNS path uses, so
        // both feed one list instead of appending to it independently.
        List<BonjourDiscovery.DiscoveredDevice> merged =
                new ArrayList<BonjourDiscovery.DiscoveredDevice>(discoveredCache);
        for (BroadcastDiscovery.DiscoveredDevice b : list) {
            boolean present = false;
            for (BonjourDiscovery.DiscoveredDevice d : merged) {
                if (d.deviceName.equals(b.deviceName)) { present = true; break; }
            }
            if (!present) merged.add(toBonjour(b));
        }
        discoveredCache = merged;
        refreshDeviceList();
    }

    private BonjourDiscovery.DiscoveredDevice toBonjour(BroadcastDiscovery.DiscoveredDevice b) {
        return BonjourDiscovery.DiscoveredDevice.from(b);
    }

    /**
     * Reads the system clipboard and pushes it to the given peer. Runs off the
     * main thread because the HTTP call blocks.
     */
    private void pushClipboardTo(final String host, final int port) {
        final ClipboardStore cs = ClipboardStore.get(this);
        final PasteItem item = cs.current();
        if (item == null) {
            main.post(new Runnable() {
                @Override
                public void run() {
                    Toast.makeText(DevicesActivity.this, R.string.nothing_to_send,
                            Toast.LENGTH_SHORT).show();
                }
            });
            return;
        }

        final PasteData data = new PasteData(
                System.currentTimeMillis(), item, item.type());
        data.appInstanceId = DeviceIdentity.appInstanceId();
        data.source = DeviceIdentity.deviceName();
        data.createTime = System.currentTimeMillis();
        data.remote = false;

        new Thread(new Runnable() {
            @Override
            public void run() {
                final boolean ok = SyncClient.pushPaste(host, port, data);
                main.post(new Runnable() {
                    @Override
                    public void run() {
                        Toast.makeText(DevicesActivity.this,
                                ok ? R.string.sent : R.string.send_failed,
                                Toast.LENGTH_SHORT).show();
                    }
                });
            }
        }, "push-paste").start();
    }

    @Override
    public void onDevicesChanged(final List<BonjourDiscovery.DiscoveredDevice> list) {
        discoveredCache = list;
        refreshAddresses(list);
        refreshDeviceList();
    }

    /**
     * Keeps remembered rows pointed at the address a peer is actually using
     * now. A laptop that changes IP keeps its device id, and without this the
     * stored row keeps failing to connect until the user re-pairs.
     */
    private void refreshAddresses(List<BonjourDiscovery.DiscoveredDevice> list) {
        if (list == null || list.isEmpty()) return;
        for (BonjourDiscovery.DiscoveredDevice d : list) {
            if (d.deviceId == null || d.deviceId.isEmpty()) continue;
            KnownPeers.updateAddress(this, d.deviceId, d.host, d.port, d.appInstanceId);
        }
    }

    private void refreshDeviceList() {
        main.post(new Runnable() {
            @Override
            public void run() {
                devices.clear();
                devices.addAll(discoveredCache);
                // A peer discovery already found stays as the primary
                // entry; the remembered address is only a stand-in
                // for a silent network.
                if (devices.isEmpty()) {
                    for (Peer p : KnownPeers.all(DevicesActivity.this)) {
                        devices.add(new BonjourDiscovery.DiscoveredDevice(
                                p.deviceId, p.host, "Paired", "", "",
                                p.host, p.port, p.deviceId));
                    }
                }
                adapter.notifyDataSetChanged();
            }
        });
    }


    @Override
    protected void onStart() {
        super.onStart();
        // A reused Activity does not re-run onCreate, so restart discovery here
        // or the list stays empty after the first onDestroy.
        if (discovery == null) {
            discovery = new BonjourDiscovery(this, this);
        }
        discovery.start();
        // Discovery only reports on change, so ask once now: without this the
        // remembered peers stay invisible until something appears or vanishes.
        refreshDeviceList();
        bindPairingPanel();
        if (broadcast == null) {
            broadcast = new BroadcastDiscovery(this, new BroadcastDiscovery.Listener() {
                @Override
                public void onBroadcastDevicesChanged(List<BroadcastDiscovery.DiscoveredDevice> list) {
                    mergeBroadcast(list);
                }
            });
        }
        broadcast.start();
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        if (discovery != null) {
            discovery.stop();
        }
        if (broadcast != null) {
            broadcast.stop();
        }
    }

    private final class DeviceAdapter extends BaseAdapter {
        @Override
        public int getCount() { return devices.size(); }

        @Override
        public BonjourDiscovery.DiscoveredDevice getItem(int position) { return devices.get(position); }

        @Override
        public long getItemId(int position) { return position; }

        @Override
        public View getView(int position, View convertView, ViewGroup parent) {
            final BonjourDiscovery.DiscoveredDevice d = getItem(position);
            float dens = getResources().getDisplayMetrics().density;
            int pad = (int) (14 * dens);

            LinearLayout card = new LinearLayout(DevicesActivity.this);
            card.setOrientation(LinearLayout.VERTICAL);
            card.setPadding(pad, pad, pad, pad);
            boolean isSelected = selected != null && selected.deviceName.equals(d.deviceName);
            card.setBackgroundColor(getResources().getColor(
                    isSelected ? R.color.primary_container : R.color.surface_container_low));

            LinearLayout row = new LinearLayout(DevicesActivity.this);
            row.setOrientation(LinearLayout.HORIZONTAL);
            row.setGravity(Gravity.CENTER_VERTICAL);

            TextView name = new TextView(DevicesActivity.this);
            name.setText(d.deviceName);
            name.setTextColor(getResources().getColor(R.color.on_surface));
            name.setTextSize(16);
            LinearLayout.LayoutParams nameLp = new LinearLayout.LayoutParams(
                    0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f);
            row.addView(name, nameLp);

            TextView dot = new TextView(DevicesActivity.this);
            dot.setText("●");
            dot.setTextColor(getResources().getColor(R.color.success));
            row.addView(dot);

            card.addView(row);

            TextView meta = new TextView(DevicesActivity.this);
            meta.setText(d.platformName + " · " + d.platformArch + " · "
                    + d.host + ":" + d.port);
            meta.setTextColor(getResources().getColor(R.color.on_surface_variant));
            meta.setTextSize(12);
            card.addView(meta);

            // Tapping the card selects it as the pairing target. The
            // code field and the pair button live in the fixed row
            // above the list, because an EditText inside a ListView item
            // cannot take focus reliably.
            card.setOnClickListener(new View.OnClickListener() {
                @Override
                public void onClick(View v) {
                    selected = d;
                    refreshSelection();
                }
            });

            // Send: pushes the current clipboard to this peer.
            TextView sendBtn = new TextView(DevicesActivity.this);
            sendBtn.setText(R.string.send_clipboard);
            sendBtn.setTextColor(getResources().getColor(R.color.on_primary));
            sendBtn.setBackgroundColor(getResources().getColor(R.color.primary));
            int sPad = (int) (14 * dens);
            sendBtn.setPadding(sPad, (int) (8 * dens), sPad, (int) (8 * dens));
            sendBtn.setOnClickListener(new View.OnClickListener() {
                @Override
                public void onClick(View v) {
                    pushClipboardTo(d.host, d.port);
                }
            });
            LinearLayout.LayoutParams sendLp = new LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
            sendLp.topMargin = (int) (8 * dens);
            sendBtn.setLayoutParams(sendLp);
            card.addView(sendBtn);

            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
            int m = (int) (8 * dens);
            lp.setMargins(0, m, 0, m);
            card.setLayoutParams(lp);
            return card;
        }
    }
}
