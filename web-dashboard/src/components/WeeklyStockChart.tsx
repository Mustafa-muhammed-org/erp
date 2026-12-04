import React, { useState, useMemo } from 'react';
import { TransactionDetail } from './TransactionModal';
import { getStoredTransactions } from '../services/storageService';
import { parseDateSafely, extractMovementDate, getLocalDateKey } from '../utils/dateFormatter';

interface WeeklySummaryPoint {
  date: string;
  inbound: number;
  outbound: number;
}

interface WeeklyStockChartProps {
  lang?: 'en' | 'ar';
  transactions?: TransactionDetail[];
  backendWeeklySummary?: WeeklySummaryPoint[] | null;
}

export default function WeeklyStockChart({ lang = 'ar', transactions, backendWeeklySummary }: WeeklyStockChartProps) {
  const isAr = lang === 'ar';
  const [hoveredIdx, setHoveredIdx] = useState<number | null>(null);

  // Resolved transactions from props or persistent storage
  const allTxs = useMemo(() => {
    return transactions !== undefined ? transactions : getStoredTransactions();
  }, [transactions]);

  // Compute rolling 7-day window ending today in client local timezone (e.g. Asia/Baghdad UTC+3)
  const { weekData, maxVal, yLabels, totalInbound, totalOutbound, hasAnyMovement } = useMemo(() => {
    const now = new Date();
    const dayNamesAr = ['الأحد', 'الإثنين', 'الثلاثاء', 'الأربعاء', 'الخميس', 'الجمعة', 'السبت'];
    const dayNamesEn = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

    // 7 local calendar days ending today: index 0 is 6 days ago, index 6 is today
    const days = [];
    for (let i = 6; i >= 0; i--) {
      const dateObj = new Date(now.getFullYear(), now.getMonth(), now.getDate() - i, 0, 0, 0, 0);

      const y = dateObj.getFullYear();
      const m = dateObj.getMonth();
      const dayNum = dateObj.getDate();
      const dow = dateObj.getDay();

      const shortDate = `${String(dayNum).padStart(2, '0')}/${String(m + 1).padStart(2, '0')}`;
      const fullDate = `${y}/${String(m + 1).padStart(2, '0')}/${String(dayNum).padStart(2, '0')}`;

      days.push({
        dayIndex: dow,
        dayAr: dayNamesAr[dow],
        dayEn: dayNamesEn[dow],
        year: y,
        month: m,
        dayNum,
        dateStr: getLocalDateKey(dateObj),
        shortDate,
        fullDate,
        isToday: i === 0,
        inbound: 0,
        outbound: 0
      });
    }

    const dayByKey = new Map(days.map(d => [d.dateStr, d]));

    if (backendWeeklySummary && Array.isArray(backendWeeklySummary) && backendWeeklySummary.length > 0) {
      for (const point of backendWeeklySummary) {
        const target = dayByKey.get(point.date);
        if (target) {
          target.inbound += Number(point.inbound) || 0;
          target.outbound += Number(point.outbound) || 0;
        }
      }
    } else if (Array.isArray(allTxs)) {
      // Calculate real aggregations per local calendar day (UTC timestamps converted to local timezone via parseDateSafely)
      for (const tx of allTxs) {
        const rawDate = extractMovementDate(tx) || (tx as any).createdAt || (tx as any).date || (tx as any).timestamp;
        const d = parseDateSafely(rawDate);
        if (!d || isNaN(d.getTime())) continue;

        const targetDay = dayByKey.get(getLocalDateKey(d));
        if (!targetDay) continue;

        const qty = Math.abs(Number(tx.qty) || 0);
        const typeLower = (tx.type || '').toLowerCase();
        const statusLower = (tx.status || '').toLowerCase();

        if (
          typeLower.includes('inbound') ||
          typeLower.includes('received') ||
          typeLower.includes('salesreturn') ||
          typeLower.includes('sales_return') ||
          typeLower.includes('adjustment_in') ||
          statusLower === 'salesreturn' ||
          tx.type === 'استلام' ||
          tx.type === 'توريد' ||
          tx.type === 'وارد' ||
          typeLower.includes('purchase') ||
          (tx.type === 'Adjustment' && Number(tx.qty) > 0)
        ) {
          targetDay.inbound += qty;
        } else if (
          typeLower.includes('outbound') ||
          typeLower.includes('dispatched') ||
          typeLower.includes('adjustment_out') ||
          tx.type === 'صرف' ||
          tx.type === 'إخراج' ||
          tx.type === 'صادر' ||
          tx.type === 'مبيعات' ||
          typeLower.includes('sale') ||
          typeLower.includes('dispatch') ||
          (tx.type === 'Adjustment' && Number(tx.qty) < 0)
        ) {
          targetDay.outbound += qty;
        }
      }
    }

    let totIn = 0;
    let totOut = 0;
    let peak = 0;

    for (const d of days) {
      totIn += d.inbound;
      totOut += d.outbound;
      if (d.inbound > peak) peak = d.inbound;
      if (d.outbound > peak) peak = d.outbound;
    }

    const hasAny = totIn > 0 || totOut > 0;

    // Calculate dynamic Y-axis maximum
    let calculatedMax = 100;
    if (peak > 0) {
      if (peak <= 10) calculatedMax = 10;
      else if (peak <= 25) calculatedMax = 25;
      else if (peak <= 50) calculatedMax = 50;
      else if (peak <= 100) calculatedMax = 100;
      else if (peak <= 250) calculatedMax = 250;
      else if (peak <= 500) calculatedMax = 500;
      else if (peak <= 1000) calculatedMax = 1000;
      else if (peak <= 2000) calculatedMax = 2000;
      else {
        const mag = Math.pow(10, Math.floor(Math.log10(peak)));
        calculatedMax = Math.ceil((peak * 1.15) / mag) * mag;
      }
    }

    const yStep = calculatedMax / 4;
    const labels = [
      calculatedMax,
      Math.round(yStep * 3),
      Math.round(yStep * 2),
      Math.round(yStep * 1),
      0
    ];

    return {
      weekData: days,
      maxVal: calculatedMax,
      yLabels: labels,
      totalInbound: totIn,
      totalOutbound: totOut,
      hasAnyMovement: hasAny
    };
  }, [allTxs]);

  return (
    <div className="weekly-chart-card">
      <div className="weekly-chart-header">
        <div>
          <h3 className="chart-title" style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap', color: 'var(--foreground)' }}>
            <span>{isAr ? 'حركة الوارد والصادر الأسبوعية' : 'Stock In vs. Stock Out (Weekly)'}</span>
            <span style={{ 
              fontSize: '11px', 
              fontWeight: 700, 
              padding: '2.5px 9px', 
              borderRadius: '9999px',
              background: hasAnyMovement ? 'rgba(16, 185, 129, 0.16)' : 'var(--muted)',
              color: hasAnyMovement ? '#059669' : 'var(--muted-foreground)',
              border: hasAnyMovement ? '1px solid rgba(16, 185, 129, 0.35)' : '1px solid var(--border)'
            }}
            className={hasAnyMovement ? 'dark:text-emerald-400 dark:bg-emerald-950/40 dark:border-emerald-700/50' : ''}
            >
              {isAr 
                ? (hasAnyMovement 
                    ? `وارد: ${totalInbound.toLocaleString()} | صادر: ${totalOutbound.toLocaleString()} ق` 
                    : 'حركات فعلية: لا توجد حركات مسجلة هذا الأسبوع')
                : (hasAnyMovement 
                    ? `In: ${totalInbound.toLocaleString()} | Out: ${totalOutbound.toLocaleString()} U` 
                    : 'Live Data: No movements recorded this week')}
            </span>
          </h3>
        </div>
        <div className="chart-legend">
          <span className="legend-item" style={{ color: 'var(--muted-foreground)' }}>
            <span className="legend-box inbound" style={{ backgroundColor: 'var(--chart-3)' }}></span> 
            {isAr ? `الوارد (${totalInbound.toLocaleString()} ق)` : `Inbound (${totalInbound.toLocaleString()} U)`}
          </span>
          <span className="legend-item" style={{ color: 'var(--muted-foreground)' }}>
            <span className="legend-box outbound" style={{ backgroundColor: 'var(--chart-1)' }}></span> 
            {isAr ? `الصادر (${totalOutbound.toLocaleString()} ق)` : `Outbound (${totalOutbound.toLocaleString()} U)`}
          </span>
        </div>
      </div>

      <div className="chart-area-with-y-axis" style={{ marginBottom: '28px' }}>
        {/* Y Axis with dynamic real units */}
        <div className="y-axis">
          <span>{yLabels[0].toLocaleString()} <small className="y-unit">{isAr ? 'ق' : 'U'}</small></span>
          <span>{yLabels[1].toLocaleString()}</span>
          <span>{yLabels[2].toLocaleString()}</span>
          <span>{yLabels[3].toLocaleString()}</span>
          <span>0</span>
        </div>

        {/* Bars Container with grid lines */}
        <div className="bars-plot-area" style={{ position: 'relative' }}>
          <div className="grid-line" style={{ top: '0%' }}></div>
          <div className="grid-line" style={{ top: '25%' }}></div>
          <div className="grid-line" style={{ top: '50%' }}></div>
          <div className="grid-line" style={{ top: '75%' }}></div>
          <div className="grid-line" style={{ top: '100%' }}></div>

          {!hasAnyMovement && (
            <div style={{
              position: 'absolute',
              inset: 0,
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'center',
              pointerEvents: 'none',
              zIndex: 2
            }}>
              <span style={{
                background: 'var(--card)',
                border: '1px dashed var(--border)',
                padding: '6px 14px',
                borderRadius: '8px',
                fontSize: '11px',
                fontWeight: 600,
                color: 'var(--muted-foreground)'
              }}>
                {isAr ? 'لا توجد حركات توريد أو صرف مسجلة خلال آخر 7 أيام' : 'No recorded stock movements during the last 7 days'}
              </span>
            </div>
          )}

          <div className="bars-columns-wrapper">
            {weekData.map((item, idx) => (
              <div 
                key={idx} 
                className="bar-group-col"
                onMouseEnter={() => setHoveredIdx(idx)}
                onMouseLeave={() => setHoveredIdx(null)}
                style={{
                  position: 'relative',
                  background: hoveredIdx === idx ? 'rgba(2, 132, 199, 0.05)' : 'transparent',
                  borderRadius: '6px',
                  transition: 'background 0.2s ease'
                }}
              >
                {hoveredIdx === idx && (
                  <div style={{
                    position: 'absolute',
                    top: '-44px',
                    left: '50%',
                    transform: 'translateX(-50%)',
                    background: '#0f172a',
                    color: '#ffffff',
                    padding: '5px 10px',
                    borderRadius: '6px',
                    fontSize: '10px',
                    fontWeight: 700,
                    whiteSpace: 'nowrap',
                    zIndex: 10,
                    boxShadow: '0 4px 12px rgba(0,0,0,0.25)',
                    pointerEvents: 'none',
                    textAlign: 'center'
                  }}>
                    <div style={{ fontWeight: 800 }}>{isAr ? item.dayAr : item.dayEn} ({item.fullDate})</div>
                    <div style={{ color: '#38bdf8', fontSize: '9px', marginTop: '2px' }}>
                      {isAr ? 'الوارد' : 'Inbound'}: {item.inbound.toLocaleString()} {isAr ? 'ق' : 'U'}
                    </div>
                    <div style={{ color: '#cbd5e1', fontSize: '9px' }}>
                      {isAr ? 'الصادر' : 'Outbound'}: {item.outbound.toLocaleString()} {isAr ? 'ق' : 'U'}
                    </div>
                  </div>
                )}
                <div className="bars-pair">
                  <div 
                    className="bar inbound-bar" 
                    style={{ 
                      height: `${maxVal > 0 ? (item.inbound / maxVal) * 100 : 0}%`,
                      backgroundColor: 'var(--chart-3)',
                      minHeight: item.inbound > 0 ? '4px' : '0px'
                    }}
                    title={`${isAr ? 'الوارد' : 'Inbound'}: ${item.inbound.toLocaleString()} ${isAr ? 'قطعة' : 'units'}`}
                  ></div>
                  <div 
                    className="bar outbound-bar" 
                    style={{ 
                      height: `${maxVal > 0 ? (item.outbound / maxVal) * 100 : 0}%`,
                      backgroundColor: 'var(--chart-1)',
                      minHeight: item.outbound > 0 ? '4px' : '0px'
                    }}
                    title={`${isAr ? 'الصادر' : 'Outbound'}: ${item.outbound.toLocaleString()} ${isAr ? 'قطعة' : 'units'}`}
                  ></div>
                </div>
                <div className="pointer-events-none absolute -bottom-[30px] left-1/2 flex -translate-x-1/2 flex-col items-center gap-px whitespace-nowrap">
                  {/* Day names are too wide for seven columns on phones; the date alone identifies the day there. */}
                  <span
                    className={`hidden text-[11px] sm:block ${
                      item.isToday ? 'font-extrabold text-primary dark:text-indigo-300' : 'font-semibold text-foreground'
                    }`}
                  >
                    {isAr ? item.dayAr : item.dayEn}
                  </span>
                  <span
                    dir="ltr"
                    className={`text-[9.5px] tabular-nums ${
                      item.isToday ? 'font-bold text-primary dark:text-indigo-300' : 'font-medium text-muted-foreground'
                    }`}
                  >
                    <span className="sm:hidden">{item.dayNum}</span>
                    <span className="hidden sm:inline">{item.shortDate}</span>
                  </span>
                </div>
              </div>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}
