package com.offlineai.mobile;

import android.animation.ValueAnimator;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.RectF;
import android.view.View;
import android.view.animation.DecelerateInterpolator;

/** 启动页圆角进度条，风格与桌面启动进度窗保持一致。 */
public final class StartupBar extends View {
    private final Paint trackPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint fillPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF rect = new RectF();
    private float progress = 0f;
    private ValueAnimator animator;
    private final float radius;

    public StartupBar(Context context) {
        super(context);
        float d = context.getResources().getDisplayMetrics().density;
        radius = 4f * d;
        trackPaint.setColor(0xFFECECEC);
        fillPaint.setColor(0xFF111111);
    }

    public void setProgress(float percent) {
        progress = Math.max(0f, Math.min(100f, percent)) / 100f;
        invalidate();
    }

    public void animateTo(float percent) {
        float target = Math.max(0f, Math.min(100f, percent)) / 100f;
        if (animator != null) animator.cancel();
        animator = ValueAnimator.ofFloat(progress, target);
        animator.setDuration(320);
        animator.setInterpolator(new DecelerateInterpolator());
        animator.addUpdateListener(new ValueAnimator.AnimatorUpdateListener() {
            @Override public void onAnimationUpdate(ValueAnimator a) {
                progress = (Float) a.getAnimatedValue();
                invalidate();
            }
        });
        animator.start();
    }

    @Override protected void onMeasure(int widthMeasureSpec, int heightMeasureSpec) {
        int w = MeasureSpec.getSize(widthMeasureSpec);
        int h = (int) (8f * getResources().getDisplayMetrics().density + 0.5f);
        setMeasuredDimension(w, h);
    }

    @Override protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        float h = getHeight();
        float w = getWidth();
        rect.set(0, 0, w, h);
        canvas.drawRoundRect(rect, radius, radius, trackPaint);
        if (progress <= 0f) return;
        float fw = Math.max(h, w * progress);
        rect.set(0, 0, fw, h);
        canvas.drawRoundRect(rect, radius, radius, fillPaint);
    }
}
