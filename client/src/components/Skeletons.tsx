export function SkeletonBlock({ className = '' }: { className?: string }) {
  return <div className={`skeleton ${className}`} aria-hidden="true" />;
}

export function OverviewSkeleton() {
  const barHeights = ['42%', '64%', '35%', '86%', '52%', '74%', '58%'];

  return (
    <div className="space-y-6" aria-label="Loading overview">
      {/* 4-column unified stat strip skeleton */}
      <section className="rounded-[12px] bg-white border border-neutral-900/8 shadow-[0_1px_2px_rgba(0,0,0,0.04)] grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 divide-y sm:divide-y-0 sm:divide-x divide-neutral-900/8">
        {[0, 1, 2, 3].map((i) => (
          <div key={i} className="p-5 space-y-3">
            <SkeletonBlock className="h-3.5 w-32" />
            <SkeletonBlock className="h-7 w-36" />
            <SkeletonBlock className="h-3 w-40" />
          </div>
        ))}
      </section>

      {/* Asymmetric 8/4 skeleton */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-6">
        <div className="lg:col-span-8 rounded-[12px] bg-white border border-neutral-900/8 p-6 shadow-[0_1px_2px_rgba(0,0,0,0.04)] space-y-6">
          <div className="flex items-start justify-between">
            <div className="space-y-2">
              <SkeletonBlock className="h-4 w-44" />
              <SkeletonBlock className="h-3 w-64" />
            </div>
            <SkeletonBlock className="h-3.5 w-24" />
          </div>

          <div className="flex items-baseline justify-between pb-3 border-b border-neutral-900/6">
            <div className="flex items-baseline gap-3">
              <SkeletonBlock className="h-6 w-28" />
              <SkeletonBlock className="h-3.5 w-24" />
            </div>
            <SkeletonBlock className="h-3.5 w-20" />
          </div>

          <div className="h-[260px] flex gap-4 pt-2">
            <div className="w-14 flex flex-col justify-between pb-6 items-end">
              {[0, 1, 2, 3].map((t) => (
                <SkeletonBlock key={t} className="h-3 w-10" />
              ))}
            </div>
            <div className="flex-1 flex flex-col">
              <div className="flex-1 flex items-end justify-between gap-3 sm:gap-5 px-2">
                {barHeights.map((h, idx) => (
                  <div key={idx} className="flex-1 h-full flex items-end justify-center">
                    <div
                      style={{ height: h }}
                      className="skeleton w-full max-w-[44px] rounded-t-[4px] rounded-b-none"
                    />
                  </div>
                ))}
              </div>
              <div className="h-6 flex items-end justify-between gap-3 sm:gap-5 px-2">
                {barHeights.map((_, idx) => (
                  <div key={idx} className="flex-1 flex justify-center">
                    <SkeletonBlock className="h-3 w-10" />
                  </div>
                ))}
              </div>
            </div>
          </div>
        </div>

        <div className="lg:col-span-4 space-y-6">
          <div className="rounded-[12px] bg-white border border-neutral-900/8 p-5 shadow-[0_1px_2px_rgba(0,0,0,0.04)] space-y-4">
            <div className="flex items-center justify-between">
              <SkeletonBlock className="h-4 w-36" />
              <SkeletonBlock className="h-4 w-16" />
            </div>
            <div className="space-y-3">
              {[0, 1, 2].map((r) => (
                <div key={r} className="flex items-center justify-between py-1">
                  <SkeletonBlock className="h-3.5 w-24" />
                  <SkeletonBlock className="h-3.5 w-20" />
                </div>
              ))}
            </div>
          </div>

          <div className="rounded-[12px] bg-white border border-neutral-900/8 p-5 shadow-[0_1px_2px_rgba(0,0,0,0.04)] space-y-3">
            <div className="flex items-center justify-between mb-1">
              <SkeletonBlock className="h-4 w-32" />
              <SkeletonBlock className="h-3.5 w-16" />
            </div>
            {[0, 1, 2, 3, 4].map((row) => (
              <div key={row} className="py-2 flex items-center justify-between gap-3 border-t border-neutral-900/6">
                <div className="space-y-1.5">
                  <SkeletonBlock className="h-3.5 w-28" />
                  <SkeletonBlock className="h-3 w-20" />
                </div>
                <div className="space-y-1.5 flex flex-col items-end">
                  <SkeletonBlock className="h-3.5 w-16" />
                  <SkeletonBlock className="h-3 w-14" />
                </div>
              </div>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}

export function TableSectionSkeleton({ rows = 6 }: { rows?: number }) {
  return (
    <div
      className="rounded-[12px] bg-white border border-neutral-900/8 shadow-[0_1px_2px_rgba(0,0,0,0.04)] overflow-hidden"
      aria-label="Loading records"
    >
      <div className="px-5 py-4 border-b border-neutral-900/8 flex items-center justify-between">
        <SkeletonBlock className="h-4 w-36" />
        <SkeletonBlock className="h-3.5 w-20" />
      </div>
      <div className="divide-y divide-neutral-900/6">
        {Array.from({ length: rows }).map((_, idx) => (
          <div key={idx} className="px-5 py-3.5 flex items-center justify-between gap-4">
            <div className="space-y-1.5 flex-1">
              <SkeletonBlock className="h-3.5 w-40" />
              <SkeletonBlock className="h-3 w-28" />
            </div>
            <SkeletonBlock className="h-3.5 w-20" />
            <SkeletonBlock className="h-3.5 w-24 hidden sm:block" />
            <SkeletonBlock className="h-6 w-24 rounded-[5px] hidden md:block" />
            <SkeletonBlock className="h-7 w-16 rounded-[6px]" />
          </div>
        ))}
      </div>
    </div>
  );
}

export function CardsGridSkeleton({ count = 4 }: { count?: number }) {
  return (
    <div className="grid grid-cols-1 md:grid-cols-2 gap-4" aria-label="Loading merchants">
      {Array.from({ length: count }).map((_, idx) => (
        <div
          key={idx}
          className="rounded-[12px] bg-white border border-neutral-900/8 p-5 shadow-[0_1px_2px_rgba(0,0,0,0.04)] space-y-4"
        >
          <div className="flex items-start justify-between">
            <div className="space-y-1.5">
              <SkeletonBlock className="h-4 w-32" />
              <SkeletonBlock className="h-3 w-40" />
            </div>
            <SkeletonBlock className="h-3.5 w-14" />
          </div>
          <div className="grid grid-cols-2 gap-4 py-3 border-y border-neutral-900/6">
            <div className="space-y-2">
              <SkeletonBlock className="h-3 w-24" />
              <SkeletonBlock className="h-5 w-28" />
            </div>
            <div className="space-y-2">
              <SkeletonBlock className="h-3 w-20" />
              <SkeletonBlock className="h-4 w-24" />
            </div>
          </div>
          <SkeletonBlock className="h-9 w-full rounded-[8px]" />
        </div>
      ))}
    </div>
  );
}
