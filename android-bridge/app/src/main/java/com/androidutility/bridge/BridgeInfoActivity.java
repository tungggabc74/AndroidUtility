package com.androidutility.bridge;

import android.app.Activity;
import android.os.Bundle;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

public final class BridgeInfoActivity extends Activity {
    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        ScrollView scroll = new ScrollView(this);
        LinearLayout layout = new LinearLayout(this);
        layout.setOrientation(LinearLayout.VERTICAL);
        int pad = (int) (24 * getResources().getDisplayMetrics().density);
        layout.setPadding(pad, pad, pad, pad);

        TextView title = new TextView(this);
        title.setText("Android Utility Metadata Bridge");
        title.setTextSize(20);
        layout.addView(title);

        TextView body = new TextView(this);
        body.setPadding(0, pad / 2, 0, 0);
        body.setTextSize(14);
        body.setText(
                "Protocol Version: " + MetadataProvider.PROTOCOL_VERSION + "\n" +
                "Companion Version: " + MetadataProvider.COMPANION_VERSION + "\n\n" +
                "This optional companion provides accurate installed application labels, " +
                "icons, launcher information, and version metadata to Android Utility over ADB.\n\n" +
                "- Runs strictly on-demand when queried over ADB.\n" +
                "- Does not open network ports or background servers.\n" +
                "- Requests no network or personal data permissions.\n" +
                "- Rejects queries from other Android applications.");
        layout.addView(body);

        scroll.addView(layout);
        setContentView(scroll);
    }
}
