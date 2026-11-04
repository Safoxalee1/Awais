package com.awais.app;

import android.app.Activity;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Bundle;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;

/**
 * A tiny starter screen: a title, a message and a button that counts taps.
 * The UI is built in code so the app needs no layout XML or extra libraries.
 */
public class MainActivity extends Activity {

    private static final String KEY_TAPS = "taps";
    private static final int COLOR_BACKGROUND = Color.parseColor("#F4F7F6");
    private static final int COLOR_ACCENT = Color.parseColor("#00796B");
    private static final int COLOR_TEXT = Color.parseColor("#1B2B28");

    private int taps;
    private TextView counter;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        if (savedInstanceState != null) {
            taps = savedInstanceState.getInt(KEY_TAPS, 0);
        }

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setGravity(Gravity.CENTER);
        root.setBackgroundColor(COLOR_BACKGROUND);
        int pad = dp(32);
        root.setPadding(pad, pad, pad, pad);

        TextView title = new TextView(this);
        title.setText(R.string.app_name);
        title.setTextSize(40);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        title.setTextColor(COLOR_ACCENT);
        title.setGravity(Gravity.CENTER);
        root.addView(title);

        TextView message = new TextView(this);
        message.setText(R.string.welcome_message);
        message.setTextSize(18);
        message.setTextColor(COLOR_TEXT);
        message.setGravity(Gravity.CENTER);
        LinearLayout.LayoutParams messageParams = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        messageParams.topMargin = dp(12);
        root.addView(message, messageParams);

        counter = new TextView(this);
        counter.setTextSize(28);
        counter.setTextColor(COLOR_TEXT);
        counter.setGravity(Gravity.CENTER);
        LinearLayout.LayoutParams counterParams = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        counterParams.topMargin = dp(40);
        root.addView(counter, counterParams);
        updateCounter();

        Button button = new Button(this);
        button.setText(R.string.tap_button);
        button.setAllCaps(false);
        button.setTextSize(18);
        button.setTextColor(Color.WHITE);
        GradientDrawable buttonBackground = new GradientDrawable();
        buttonBackground.setColor(COLOR_ACCENT);
        buttonBackground.setCornerRadius(dp(28));
        button.setBackground(buttonBackground);
        button.setPadding(dp(32), dp(12), dp(32), dp(12));
        button.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                taps++;
                updateCounter();
            }
        });
        LinearLayout.LayoutParams buttonParams = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, dp(56));
        buttonParams.topMargin = dp(16);
        root.addView(button, buttonParams);

        setContentView(root);
    }

    @Override
    protected void onSaveInstanceState(Bundle outState) {
        super.onSaveInstanceState(outState);
        outState.putInt(KEY_TAPS, taps);
    }

    private void updateCounter() {
        counter.setText(getString(R.string.taps_label, taps));
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }
}
