package com.androidutility.bridge;

import android.content.ContentProvider;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ApplicationInfo;
import android.content.pm.InstallSourceInfo;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.drawable.BitmapDrawable;
import android.graphics.drawable.Drawable;
import android.net.Uri;
import android.os.Binder;
import android.os.Build;
import android.os.ParcelFileDescriptor;
import android.os.Process;
import android.util.Base64;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.FileNotFoundException;
import java.io.IOException;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/**
 * On-demand Android metadata bridge ContentProvider queried via `adb shell content read`.
 *
 * Supported read URIs:
 * - content://com.androidutility.bridge.provider/v1/status
 * - content://com.androidutility.bridge.provider/v1/packages
 * - content://com.androidutility.bridge.provider/v1/icons?size=48&packages=pkg1,pkg2,...
 *
 * Security: Strictly restricts access to ADB shell (SHELL_UID), root (ROOT_UID), and self.
 */
public final class MetadataProvider extends ContentProvider {
    public static final int PROTOCOL_VERSION = 1;
    public static final String COMPANION_VERSION = "1.0.0";
    public static final int COMPANION_VERSION_CODE = 1;
    private static final int MAX_ICONS_PER_REQUEST = 40;

    @Override
    public boolean onCreate() {
        return true;
    }

    @Override
    public ParcelFileDescriptor openFile(Uri uri, String mode) throws FileNotFoundException {
        enforceAdbCaller();

        final Context context = getContext();
        if (context == null) {
            throw new FileNotFoundException("Provider context unavailable.");
        }

        final String path = uri != null && uri.getPath() != null ? uri.getPath() : "";
        final byte[] payload;

        try {
            if ("/v1/status".equals(path)) {
                payload = buildStatusJson(context).getBytes(StandardCharsets.UTF_8);
            } else if ("/v1/packages".equals(path)) {
                payload = buildPackagesJson(context).getBytes(StandardCharsets.UTF_8);
            } else if ("/v1/icons".equals(path) || path.startsWith("/v1/icons/")) {
                String packagesParam = uri.getQueryParameter("packages");
                String sizeToken = uri.getQueryParameter("size");
                if ((sizeToken == null || sizeToken.isEmpty()) && path.startsWith("/v1/icons/")) {
                    sizeToken = path.substring("/v1/icons/".length());
                }
                int iconSize = parseIntClamped(sizeToken, 48, 16, 128);
                payload = buildIconsJson(context, packagesParam, iconSize).getBytes(StandardCharsets.UTF_8);
            } else {
                payload = buildErrorJson("Unsupported endpoint path: " + path).getBytes(StandardCharsets.UTF_8);
            }
        } catch (Exception ex) {
            byte[] errBytes;
            try {
                errBytes = buildErrorJson("Bridge error: " + ex.getMessage()).getBytes(StandardCharsets.UTF_8);
            } catch (Exception ignored) {
                errBytes = "{\"protocolVersion\":1,\"error\":\"Internal bridge error\"}".getBytes(StandardCharsets.UTF_8);
            }
            return streamBytesViaPipe(errBytes);
        }

        return streamBytesViaPipe(payload);
    }

    private void enforceAdbCaller() {
        int callingUid = Binder.getCallingUid();
        if (callingUid != Process.SHELL_UID &&
                callingUid != Process.ROOT_UID &&
                callingUid != Process.myUid()) {
            throw new SecurityException("Android Utility Bridge restricts access to ADB shell.");
        }
    }

    private static ParcelFileDescriptor streamBytesViaPipe(final byte[] data) throws FileNotFoundException {
        try {
            final ParcelFileDescriptor[] pipe = ParcelFileDescriptor.createPipe();
            final ParcelFileDescriptor readEnd = pipe[0];
            final ParcelFileDescriptor writeEnd = pipe[1];

            Thread writerThread = new Thread(new Runnable() {
                @Override
                public void run() {
                    try (OutputStream out = new ParcelFileDescriptor.AutoCloseOutputStream(writeEnd)) {
                        out.write(data);
                        out.flush();
                    } catch (IOException ignored) {
                    }
                }
            }, "BridgePipeWriter");
            writerThread.start();

            return readEnd;
        } catch (IOException ex) {
            throw new FileNotFoundException("Unable to open pipe stream: " + ex.getMessage());
        }
    }

    private static String buildStatusJson(Context context) throws JSONException {
        JSONObject root = new JSONObject();
        root.put("protocolVersion", PROTOCOL_VERSION);
        root.put("companionVersion", COMPANION_VERSION);
        root.put("companionVersionCode", COMPANION_VERSION_CODE);
        root.put("androidApi", Build.VERSION.SDK_INT);
        root.put("locale", getCurrentLocaleTag());
        root.put("userId", getCurrentUserId());
        root.put("hasQueryAllPackages", hasQueryAllPackagesPermission(context));
        root.put("status", "ready");
        return root.toString();
    }

    @SuppressWarnings("deprecation")
    private static String buildPackagesJson(Context context) throws JSONException {
        PackageManager pm = context.getPackageManager();
        JSONObject root = new JSONObject();
        JSONArray packagesArray = new JSONArray();
        JSONArray warningsArray = new JSONArray();
        boolean partial = false;

        Map<String, List<JSONObject>> launcherMap = collectLauncherActivities(pm);

        List<PackageInfo> installed;
        if (Build.VERSION.SDK_INT >= 33) {
            installed = pm.getInstalledPackages(PackageManager.PackageInfoFlags.of(0));
        } else {
            installed = pm.getInstalledPackages(0);
        }

        if (installed != null) {
            for (PackageInfo pkgInfo : installed) {
                if (pkgInfo == null || pkgInfo.packageName == null) {
                    continue;
                }
                try {
                    ApplicationInfo appInfo = pkgInfo.applicationInfo;
                    JSONObject item = new JSONObject();
                    item.put("packageName", pkgInfo.packageName);

                    boolean hasRealLabel = false;
                    String resolvedLabel = "";
                    if (appInfo != null) {
                        boolean declaresLabel = (appInfo.labelRes != 0) ||
                                (appInfo.nonLocalizedLabel != null && appInfo.nonLocalizedLabel.length() > 0);
                        CharSequence rawLabel = pm.getApplicationLabel(appInfo);
                        if (rawLabel != null && rawLabel.length() > 0) {
                            String candidate = rawLabel.toString().trim();
                            if (declaresLabel || !candidate.equals(pkgInfo.packageName)) {
                                hasRealLabel = true;
                                resolvedLabel = candidate;
                            }
                        }
                    }

                    item.put("hasLabel", hasRealLabel);
                    item.put("label", hasRealLabel ? resolvedLabel : "");
                    item.put("versionName", pkgInfo.versionName != null ? pkgInfo.versionName : "");

                    long versionCode = Build.VERSION.SDK_INT >= 28
                            ? pkgInfo.getLongVersionCode()
                            : (long) pkgInfo.versionCode;
                    item.put("versionCode", versionCode);

                    boolean isSystem = appInfo != null &&
                            ((appInfo.flags & (ApplicationInfo.FLAG_SYSTEM | ApplicationInfo.FLAG_UPDATED_SYSTEM_APP)) != 0);
                    item.put("isSystem", isSystem);
                    item.put("isEnabled", appInfo != null && appInfo.enabled);
                    item.put("firstInstallTime", pkgInfo.firstInstallTime);
                    item.put("lastUpdateTime", pkgInfo.lastUpdateTime);
                    item.put("sourceDir", appInfo != null && appInfo.sourceDir != null ? appInfo.sourceDir : "");

                    JSONArray splits = new JSONArray();
                    if (appInfo != null && appInfo.splitSourceDirs != null) {
                        for (String splitPath : appInfo.splitSourceDirs) {
                            if (splitPath != null && splitPath.length() > 0) {
                                splits.put(splitPath);
                            }
                        }
                    }
                    item.put("splitSourceDirs", splits);

                    item.put("targetSdk", appInfo != null ? appInfo.targetSdkVersion : 0);
                    int minSdk = (appInfo != null && Build.VERSION.SDK_INT >= 24) ? appInfo.minSdkVersion : 0;
                    item.put("minSdk", minSdk);
                    item.put("installerPackage", resolveInstallerPackage(pm, pkgInfo.packageName));

                    JSONArray launchers = new JSONArray();
                    List<JSONObject> pkgLaunchers = launcherMap.get(pkgInfo.packageName);
                    if (pkgLaunchers != null) {
                        for (JSONObject lObj : pkgLaunchers) {
                            launchers.put(lObj);
                        }
                    }
                    item.put("launchers", launchers);

                    packagesArray.put(item);
                } catch (Exception ex) {
                    partial = true;
                    warningsArray.put("Partial metadata for " + pkgInfo.packageName + ": " + ex.getMessage());
                }
            }
        }

        root.put("protocolVersion", PROTOCOL_VERSION);
        root.put("companionVersion", COMPANION_VERSION);
        root.put("locale", getCurrentLocaleTag());
        root.put("userId", getCurrentUserId());
        root.put("partial", partial);
        root.put("warnings", warningsArray);
        root.put("packages", packagesArray);
        return root.toString();
    }

    @SuppressWarnings("deprecation")
    private static Map<String, List<JSONObject>> collectLauncherActivities(PackageManager pm) {
        Map<String, List<JSONObject>> map = new HashMap<>();
        try {
            Intent intent = new Intent(Intent.ACTION_MAIN);
            intent.addCategory(Intent.CATEGORY_LAUNCHER);

            List<ResolveInfo> resolved;
            if (Build.VERSION.SDK_INT >= 33) {
                resolved = pm.queryIntentActivities(intent, PackageManager.ResolveInfoFlags.of(0));
            } else {
                resolved = pm.queryIntentActivities(intent, 0);
            }

            if (resolved != null) {
                for (ResolveInfo ri : resolved) {
                    if (ri == null || ri.activityInfo == null || ri.activityInfo.packageName == null) {
                        continue;
                    }
                    String pkg = ri.activityInfo.packageName;
                    String cls = ri.activityInfo.name != null ? ri.activityInfo.name : "";
                    String comp = pkg + "/" + cls;
                    CharSequence labelCs = ri.loadLabel(pm);
                    String label = labelCs != null ? labelCs.toString().trim() : "";

                    JSONObject entry = new JSONObject();
                    entry.put("component", comp);
                    entry.put("label", label);

                    List<JSONObject> list = map.get(pkg);
                    if (list == null) {
                        list = new ArrayList<>();
                        map.put(pkg, list);
                    }
                    list.add(entry);
                }
            }
        } catch (Exception ignored) {
        }
        return map;
    }

    @SuppressWarnings("deprecation")
    private static String resolveInstallerPackage(PackageManager pm, String packageName) {
        try {
            if (Build.VERSION.SDK_INT >= 30) {
                InstallSourceInfo src = pm.getInstallSourceInfo(packageName);
                if (src != null && src.getInstallingPackageName() != null) {
                    return src.getInstallingPackageName();
                }
            } else {
                String installer = pm.getInstallerPackageName(packageName);
                if (installer != null) {
                    return installer;
                }
            }
        } catch (Exception ignored) {
        }
        return "";
    }

    private static String buildIconsJson(Context context, String packagesParam, int iconSizePx) throws JSONException {
        JSONObject root = new JSONObject();
        JSONObject iconsObj = new JSONObject();
        boolean partial = false;

        if (packagesParam != null && packagesParam.trim().length() > 0) {
            PackageManager pm = context.getPackageManager();
            String[] tokens = packagesParam.split(",");
            int processed = 0;

            for (String rawPkg : tokens) {
                if (processed >= MAX_ICONS_PER_REQUEST) {
                    partial = true;
                    break;
                }

                String pkg = rawPkg != null ? rawPkg.trim() : "";
                if (pkg.isEmpty()) {
                    continue;
                }
                processed++;

                try {
                    Drawable icon = pm.getApplicationIcon(pkg);
                    byte[] pngBytes = renderDrawableToPng(icon, iconSizePx);
                    if (pngBytes != null && pngBytes.length > 0) {
                        iconsObj.put(pkg, Base64.encodeToString(pngBytes, Base64.NO_WRAP));
                    }
                } catch (Exception ignored) {
                    partial = true;
                }
            }
        }

        root.put("protocolVersion", PROTOCOL_VERSION);
        root.put("partial", partial);
        root.put("icons", iconsObj);
        return root.toString();
    }

    private static byte[] renderDrawableToPng(Drawable drawable, int targetSize) {
        if (drawable == null) {
            return null;
        }

        Bitmap bitmap = null;
        boolean created = false;
        try {
            if (drawable instanceof BitmapDrawable) {
                Bitmap src = ((BitmapDrawable) drawable).getBitmap();
                if (src != null && !src.isRecycled()) {
                    if (src.getWidth() <= targetSize && src.getHeight() <= targetSize) {
                        bitmap = src;
                    } else {
                        bitmap = Bitmap.createScaledBitmap(src, targetSize, targetSize, true);
                        created = true;
                    }
                }
            }

            if (bitmap == null) {
                bitmap = Bitmap.createBitmap(targetSize, targetSize, Bitmap.Config.ARGB_8888);
                created = true;
                Canvas canvas = new Canvas(bitmap);
                drawable.setBounds(0, 0, targetSize, targetSize);
                drawable.draw(canvas);
            }

            ByteArrayOutputStream baos = new ByteArrayOutputStream();
            bitmap.compress(Bitmap.CompressFormat.PNG, 90, baos);
            return baos.toByteArray();
        } finally {
            if (created && bitmap != null && !bitmap.isRecycled()) {
                bitmap.recycle();
            }
        }
    }

    private static boolean hasQueryAllPackagesPermission(Context context) {
        if (Build.VERSION.SDK_INT < 30) {
            return true;
        }
        return context.checkSelfPermission("android.permission.QUERY_ALL_PACKAGES")
                == PackageManager.PERMISSION_GRANTED;
    }

    private static String getCurrentLocaleTag() {
        Locale loc = Locale.getDefault();
        return loc != null ? loc.toLanguageTag() : "";
    }

    private static int getCurrentUserId() {
        return Process.myUid() / 100000;
    }

    private static int parseIntClamped(String val, int fallback, int min, int max) {
        if (val == null || val.trim().isEmpty()) return fallback;
        try {
            int parsed = Integer.parseInt(val.trim());
            return Math.max(min, Math.min(max, parsed));
        } catch (NumberFormatException ex) {
            return fallback;
        }
    }

    private static String buildErrorJson(String message) throws JSONException {
        JSONObject obj = new JSONObject();
        obj.put("protocolVersion", PROTOCOL_VERSION);
        obj.put("error", message != null ? message : "Unknown error");
        return obj.toString();
    }

    @Override public Cursor query(Uri uri, String[] projection, String selection, String[] selectionArgs, String sortOrder) { return null; }
    @Override public String getType(Uri uri) { return "application/json"; }
    @Override public Uri insert(Uri uri, ContentValues values) { return null; }
    @Override public int delete(Uri uri, String selection, String[] selectionArgs) { return 0; }
    @Override public int update(Uri uri, ContentValues values, String selection, String[] selectionArgs) { return 0; }
}
