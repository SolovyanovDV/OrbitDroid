package dev.orbitdroid;

import android.content.Context;
import android.content.Intent;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.content.res.Configuration;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.drawable.Drawable;
import android.os.Looper;
import android.util.Base64;
import java.io.ByteArrayOutputStream;
import java.util.HashSet;
import java.util.Locale;

// Called once by the emulator shell. No installed agent and no background service.
public final class Index {
    private static String icon(ResolveInfo item, PackageManager pm) {
        try {
            Drawable drawable = item.activityInfo.applicationInfo.loadIcon(pm);
            if (drawable == null) return "";
            Bitmap bitmap = Bitmap.createBitmap(112, 112, Bitmap.Config.ARGB_8888);
            drawable.setBounds(0,0,112,112);
            drawable.draw(new Canvas(bitmap));
            ByteArrayOutputStream bytes = new ByteArrayOutputStream();
            bitmap.compress(Bitmap.CompressFormat.PNG,100,bytes);
            bitmap.recycle();
            return Base64.encodeToString(bytes.toByteArray(),Base64.NO_WRAP);
        } catch (Throwable ignored) { return ""; }
    }

    public static void main(String[] args) throws Exception {
        if (Looper.getMainLooper()==null) Looper.prepareMainLooper();
        Class<?> thread = Class.forName("android.app.ActivityThread");
        Object main = thread.getMethod("systemMain").invoke(null);
        Context ctx = (Context)thread.getMethod("getSystemContext").invoke(main);
        Configuration cfg = new Configuration(ctx.getResources().getConfiguration());
        cfg.setLocale(new Locale("ru","RU"));
        PackageManager pm = ctx.createConfigurationContext(cfg).getPackageManager();
        HashSet<String> seen = new HashSet<String>();
        Intent filter = new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER);
        for (ResolveInfo item : pm.queryIntentActivities(filter,0)) {
            ApplicationInfo app = item.activityInfo.applicationInfo;
            if (!item.activityInfo.exported || !seen.add(app.packageName)) continue;
            String name = app.packageName;
            try { name = app.loadLabel(pm).toString(); } catch (Throwable ignored) {}
            boolean system = (app.flags & ApplicationInfo.FLAG_SYSTEM)!=0;
            System.out.println("APP\t"+app.packageName+"\t"+(system ? 1:0)+"\t"+
                Base64.encodeToString(name.getBytes("UTF-8"),Base64.NO_WRAP)+"\t"+icon(item,pm));
        }
        System.out.println("END");
        System.out.flush();
        System.exit(0);
    }
}
