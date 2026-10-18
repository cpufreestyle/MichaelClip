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
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.TextView;
import android.widget.Toast;

import com.michaelqiu.clip.R;
import com.michaelqiu.clip.core.BonjourDiscovery;
import com.michaelqiu.clip.core.BroadcastDiscovery;
import com.michaelqiu.clip.core.PairingClient;
import com.michaelqiu.clip.core.PairingCode;
import com.michaelqiu.clip.core.SyncServer;

import java.util.ArrayList;
import java.util.List;

/**
 * Devices screen, mirrors com.crosspaste.ui.devices.DevicesContentViewKt.
 * Lists the peers found over mDNS and offers pairing plus paste push.
 */
public final class DevicesActivity extends Activity implements BonjourDiscovery.Listener {
    /** NsdManager can be dead on some OEM builds; UDP broadcast covers that case. */
    private BroadcastDiscovery broadcast;
    private BonjourDiscovery discovery;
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
        list.setEmptyView(findViewById(R.id.device_empty));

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
        broadcast = new BroadcastDiscovery(this, new BroadcastDiscovery.Listener() {
            @Override
            public void onBroadcastDevicesChanged(List<BroadcastDiscovery.DiscoveredDevice> list) {
                mergeBroadcast(list);
            }
        });
    }

    /** Fold broadcast results into the same list the adapter renders. */
    private void mergeBroadcast(final List<BroadcastDiscovery.DiscoveredDevice> list) {
        main.post(new Runnable() {
            @Override
            public void run() {
                for (BroadcastDiscovery.DiscoveredDevice b : list) {
                    boolean present = false;
                    for (BonjourDiscovery.DiscoveredDevice d : devices) {
                        if (d.deviceName.equals(b.deviceName)) { present = true; break; }
                    }
                    if (!present) devices.add(toBonjour(b));
                }
                adapter.notifyDataSetChanged();
            }
        });
    }

    private BonjourDiscovery.DiscoveredDevice toBonjour(BroadcastDiscovery.DiscoveredDevice b) {
        return BonjourDiscovery.DiscoveredDevice.from(b);
    }

    @Override
    public void onDevicesChanged(final List<BonjourDiscovery.DiscoveredDevice> list) {
        main.post(new Runnable() {
            @Override
            public void run() {
                devices.clear();
                devices.addAll(list);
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
            card.setBackgroundColor(getResources().getColor(R.color.surface_container_low));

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

            // Pairing: the code the peer shows in its own UI.
            LinearLayout pairRow = new LinearLayout(DevicesActivity.this);
            pairRow.setOrientation(LinearLayout.HORIZONTAL);
            pairRow.setGravity(Gravity.CENTER_VERTICAL);

            final EditText code = new EditText(DevicesActivity.this);
            code.setHint(R.string.pairing_code_hint);
            code.setInputType(android.text.InputType.TYPE_CLASS_NUMBER);
            code.setTextColor(getResources().getColor(R.color.on_surface));
            code.setHintTextColor(getResources().getColor(R.color.on_surface_variant));
            LinearLayout.LayoutParams codeLp = new LinearLayout.LayoutParams(
                    0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f);
            pairRow.addView(code, codeLp);

            TextView pairBtn = new TextView(DevicesActivity.this);
            pairBtn.setText(R.string.pair);
            pairBtn.setTextColor(getResources().getColor(R.color.on_primary));
            pairBtn.setBackgroundColor(getResources().getColor(R.color.primary));
            int btnPad = (int) (14 * dens);
            pairBtn.setPadding(btnPad, (int) (6 * dens), btnPad, (int) (6 * dens));
            pairBtn.setOnClickListener(new View.OnClickListener() {
                @Override
                public void onClick(View v) {
                    String token = code.getText().toString().trim();
                    if (token.length() != 6) {
                        Toast.makeText(DevicesActivity.this, R.string.pairing_code_hint,
                                Toast.LENGTH_SHORT).show();
                        return;
                    }
                    final String result = PairingClient.get().trust(d.host, d.port, token);
                    main.post(new Runnable() {
                        @Override
                        public void run() {
                            Toast.makeText(DevicesActivity.this,
                                    result == null ? "pair failed" : result,
                                    Toast.LENGTH_LONG).show();
                        }
                    });
                }
            });
            pairRow.addView(pairBtn);
            card.addView(pairRow);

            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
            int m = (int) (8 * dens);
            lp.setMargins(0, m, 0, m);
            card.setLayoutParams(lp);
            return card;
        }
    }
}
