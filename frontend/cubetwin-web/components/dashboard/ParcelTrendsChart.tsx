"use client";

import {
  Area,
  AreaChart,
  CartesianGrid,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";

type HourlyParcels = {
  hour: string;
  parcels: number;
};

// Fixed simulated data (sums to 1,284 parcels, matching the KPI card).
const hourlyData: HourlyParcels[] = [
  { hour: "06:00", parcels: 80 },
  { hour: "07:00", parcels: 112 },
  { hour: "08:00", parcels: 145 },
  { hour: "09:00", parcels: 188 },
  { hour: "10:00", parcels: 220 },
  { hour: "11:00", parcels: 251 },
  { hour: "12:00", parcels: 288 },
];

export default function ParcelTrendsChart() {
  return (
    <div>
      <p className="-mt-2 mb-4 text-xs text-slate-500">
        Simulated hourly parcels processed · 1,284 total
      </p>
      <div className="h-64 w-full">
        <ResponsiveContainer width="100%" height="100%">
          <AreaChart
            data={hourlyData}
            margin={{ top: 8, right: 8, left: -16, bottom: 0 }}
          >
            <defs>
              <linearGradient id="parcelFill" x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stopColor="#2563eb" stopOpacity={0.2} />
                <stop offset="100%" stopColor="#2563eb" stopOpacity={0} />
              </linearGradient>
            </defs>
            <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" vertical={false} />
            <XAxis
              dataKey="hour"
              tick={{ fontSize: 12, fill: "#64748b" }}
              tickLine={false}
              axisLine={{ stroke: "#e2e8f0" }}
              interval="preserveStartEnd"
              minTickGap={8}
            />
            <YAxis
              tick={{ fontSize: 12, fill: "#64748b" }}
              tickLine={false}
              axisLine={false}
              allowDecimals={false}
            />
            <Tooltip
              formatter={(value) => [`${value} parcels`, "Processed"]}
              labelFormatter={(label) => `Hour: ${label}`}
              contentStyle={{
                borderRadius: 8,
                border: "1px solid #e2e8f0",
                fontSize: 12,
              }}
            />
            <Area
              type="monotone"
              dataKey="parcels"
              stroke="#2563eb"
              strokeWidth={2}
              fill="url(#parcelFill)"
            />
          </AreaChart>
        </ResponsiveContainer>
      </div>
    </div>
  );
}
