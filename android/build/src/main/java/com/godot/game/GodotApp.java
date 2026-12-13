/**************************************************************************/
/*  GodotApp.java                                                         */
/**************************************************************************/
/*                         This file is part of:                          */
/*                             GODOT ENGINE                               */
/*                        https://godotengine.org                         */
/**************************************************************************/
/* Copyright (c) 2014-present Godot Engine contributors (see AUTHORS.md). */
/* Copyright (c) 2007-2014 Juan Linietsky, Ariel Manzur.                  */
/*                                                                        */
/* Permission is hereby granted, free of charge, to any person obtaining  */
/* a copy of this software and associated documentation files (the        */
/* "Software"), to deal in the Software without restriction, including    */
/* without limitation the rights to use, copy, modify, merge, publish,    */
/* distribute, sublicense, and/or sell copies of the Software, and to     */
/* permit persons to whom the Software is furnished to do so, subject to  */
/* the following conditions:                                              */
/*                                                                        */
/* The above copyright notice and this permission notice shall be         */
/* included in all copies or substantial portions of the Software.        */
/*                                                                        */
/* THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,        */
/* EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF     */
/* MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. */
/* IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY   */
/* CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,   */
/* TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE      */
/* SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.                 */
/**************************************************************************/

package com.godot.game;

import org.godotengine.godot.Godot;
import org.godotengine.godot.GodotActivity;

import android.os.Bundle;
import android.system.Os;
import android.util.Log;
import android.view.View;
import android.graphics.Color;
import androidx.core.graphics.Insets;
import androidx.core.view.ViewCompat;
import androidx.core.view.WindowInsetsCompat;

import androidx.activity.EdgeToEdge;
import androidx.core.splashscreen.SplashScreen;

import java.io.File;

/**
 * Template activity for Godot Android builds.
 * Feel free to extend and modify this class for your custom logic.
 */
public class GodotApp extends GodotActivity {
	static {
		// .NET libraries.
		if (BuildConfig.FLAVOR.equals("mono")) {
			try {
				Log.v("GODOT", "Loading System.Security.Cryptography.Native.Android library");
				System.loadLibrary("System.Security.Cryptography.Native.Android");
			} catch (UnsatisfiedLinkError e) {
				Log.e("GODOT", "Unable to load System.Security.Cryptography.Native.Android library");
			}
		}
	}

	private final Runnable updateWindowAppearance = () -> {
		Godot godot = getGodot();
		if (godot != null) {
			godot.enableImmersiveMode(godot.isInImmersiveMode(), true);
			godot.enableEdgeToEdge(godot.isInEdgeToEdgeMode(), true);
			godot.setSystemBarsAppearance();
		}
	};

	@Override
	public void onCreate(Bundle savedInstanceState) {
		exportExternalFilesDir();
		SplashScreen splashScreen = SplashScreen.installSplashScreen(this);
		EdgeToEdge.enable(this);
		super.onCreate(savedInstanceState);
		View content = findViewById(android.R.id.content);
		content.setBackgroundColor(Color.BLACK);
		content.getViewTreeObserver().addOnGlobalLayoutListener(() -> fitGameSurface(content));

		Godot godot = getGodot();
		if (godot != null && godot.getDisableGodotSplash()) {
			splashScreen.setKeepOnScreenCondition(() -> godot.getRunStatus() != Godot.RunStatus.STARTED);
		}
	}

	/** 将应用专属外部存储目录写入进程环境变量，供 C# 侧定位免 Root 的外部 Mod 目录。 */
	private void exportExternalFilesDir() {
		try {
			File externalDir = getExternalFilesDir(null);
			if (externalDir != null) {
				Os.setenv("HPD_EXTERNAL_FILES_DIR", externalDir.getAbsolutePath(), true);
				Log.i("HPD", "External files dir: " + externalDir.getAbsolutePath());
			}
		} catch (Exception e) {
			Log.w("HPD", "Failed to export external files dir: " + e.getMessage());
		}
	}

	/** 按真实窗口边界缩小整个游戏画面。挖孔整边留黑，仅给有可点击按键的导航栏留位。 */
	private void fitGameSurface(View content) {
		WindowInsetsCompat bars = ViewCompat.getRootWindowInsets(content);
		if (bars == null || content.getWidth() == 0 || content.getHeight() == 0) return;
		Insets cutout = bars.getInsetsIgnoringVisibility(WindowInsetsCompat.Type.displayCutout());
		Insets nav = bars.getInsetsIgnoringVisibility(WindowInsetsCompat.Type.navigationBars());
		Insets keys = bars.getInsetsIgnoringVisibility(WindowInsetsCompat.Type.tappableElement());
		Insets safe = Insets.max(cutout, Insets.min(nav, keys));

		// 部分系统已在 decor 层留边，只补齐内容区实际覆盖的部分。
		View decor = getWindow().getDecorView();
		int[] origin = new int[2];
		content.getLocationInWindow(origin);
		int left = Math.max(0, safe.left - origin[0]);
		int top = Math.max(0, safe.top - origin[1]);
		int right = Math.max(0, safe.right - (decor.getWidth() - origin[0] - content.getWidth()));
		int bottom = Math.max(0, safe.bottom - (decor.getHeight() - origin[1] - content.getHeight()));
		if (content.getPaddingLeft() != left || content.getPaddingTop() != top ||
				content.getPaddingRight() != right || content.getPaddingBottom() != bottom) {
			content.setPadding(left, top, right, bottom);
			Log.i("HPD", "Game insets: " + left + "," + top + "," + right + "," + bottom);
		}
	}

	@Override
	public void onResume() {
		super.onResume();
		updateWindowAppearance.run();
	}

	@Override
	public void onGodotMainLoopStarted() {
		super.onGodotMainLoopStarted();
		runOnUiThread(updateWindowAppearance);
	}

	@Override
	public void onGodotForceQuit(Godot instance) {
		if (!BuildConfig.FLAVOR.equals("instrumented")) {
			// For instrumented builds, we disable force-quitting to allow the instrumented tests to complete
			// successfully, otherwise they fail when the process crashes.
			super.onGodotForceQuit(instance);
		}
	}

	@Override
	protected boolean isPiPEnabled() {
		return true;
	}
}
