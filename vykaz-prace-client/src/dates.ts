export function today(): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Prague' }).format(new Date());
}

export function monthRange(month: string): { from: string; to: string } {
  const [year, value] = month.split('-').map(Number);
  const lastDay = new Date(Date.UTC(year, value, 0)).getUTCDate();
  return { from: `${month}-01`, to: `${month}-${String(lastDay).padStart(2, '0')}` };
}

export function decemberToToday(value = today()): { from: string; to: string } {
  const year = Number(value.slice(0, 4));
  const decemberYear = Number(value.slice(5, 7)) === 12 ? year : year - 1;
  return { from: `${decemberYear}-12-01`, to: value };
}

export function formatDate(value: string): string {
  return new Intl.DateTimeFormat('cs-CZ', { dateStyle: 'medium', timeZone: 'UTC' })
    .format(new Date(`${value}T00:00:00Z`));
}

export function formatWeekday(value: string): string {
  return new Intl.DateTimeFormat('cs-CZ', { weekday: 'long', timeZone: 'UTC' })
    .format(new Date(`${value}T00:00:00Z`));
}

export function formatMonth(value: string): string {
  const formatted = new Intl.DateTimeFormat('cs-CZ', { month: 'long', year: 'numeric', timeZone: 'UTC' })
    .format(new Date(`${value}-01T00:00:00Z`));
  return formatted[0].toLocaleUpperCase('cs-CZ') + formatted.slice(1);
}

export function groupByDate<T extends { date: string; startTime?: string | null }>(items: readonly T[], direction: 'asc' | 'desc' = 'desc'): Array<{ date: string; items: T[] }> {
  const groups = new Map<string, T[]>();
  for (const item of items) {
    const group = groups.get(item.date);
    if (group) group.push(item);
    else groups.set(item.date, [item]);
  }
  return [...groups.entries()]
    .sort(([left], [right]) => direction === 'asc' ? left.localeCompare(right) : right.localeCompare(left))
    .map(([date, groupedItems]) => ({
      date,
      items: groupedItems.sort((left, right) => {
        if (!left.startTime) return right.startTime ? 1 : 0;
        if (!right.startTime) return -1;
        return left.startTime.localeCompare(right.startTime);
      }),
    }));
}

export function groupByMonth<T extends { date: string }>(
    groups: readonly { date: string; items: T[] }[],
): Array<{ month: string; days: { date: string; items: T[] }[] }> {
    const months: Array<{ month: string; days: { date: string; items: T[] }[] }> = [];
    for (const group of groups) {
      const month = group.date.slice(0, 7);
      const current = months[months.length - 1];
      if (current?.month === month) current.days.push(group);
      else months.push({ month, days: [group] });
    }
    return months;
}

export function groupByWeek<T extends { date: string }>(
  groups: readonly { date: string; items: T[] }[],
): Array<{ week: string; from: string; to: string; days: { date: string; items: T[] }[] }> {
  const weeks: Array<{ week: string; from: string; to: string; days: { date: string; items: T[] }[] }> = [];
  for (const group of groups) {
    const date = new Date(`${group.date}T00:00:00Z`);
    const day = date.getUTCDay();
    const mondayOffset = day === 0 ? -6 : 1 - day;
    const monday = new Date(date);
    monday.setUTCDate(date.getUTCDate() + mondayOffset);
    const sunday = new Date(monday);
    sunday.setUTCDate(monday.getUTCDate() + 6);
    const from = monday.toISOString().slice(0, 10);
    const to = sunday.toISOString().slice(0, 10);
    const week = from;
    const current = weeks[weeks.length - 1];
    if (current?.week === week) current.days.push(group);
    else weeks.push({ week, from, to, days: [group] });
  }
  return weeks;
}

export function groupWeeksByMonth<T extends { date: string }>(
  weeks: readonly { week: string; from: string; to: string; days: { date: string; items: T[] }[] }[],
): Array<{ month: string; weeks: { week: string; from: string; to: string; days: { date: string; items: T[] }[] }[] }> {
  const months: Array<{
    month: string;
    weeks: { week: string; from: string; to: string; days: { date: string; items: T[] }[] }[];
  }> = [];
  for (const week of weeks) {
    const month = week.from.slice(0, 7);
    const current = months[months.length - 1];
    if (current?.month === month) current.weeks.push(week);
    else months.push({ month, weeks: [week] });
  }
  return months;
}

export function formatWeekRange(from: string, to: string): string {
  const fromDate = new Date(`${from}T00:00:00Z`);
  const toDate = new Date(`${to}T00:00:00Z`);
  const sameYear = fromDate.getUTCFullYear() === toDate.getUTCFullYear();
  const sameMonth = sameYear && fromDate.getUTCMonth() === toDate.getUTCMonth();
  const day = (date: Date) => String(date.getUTCDate()).padStart(2, '0');
  const month = (date: Date) => String(date.getUTCMonth() + 1).padStart(2, '0');
  if (sameMonth) return `${day(fromDate)}.–${day(toDate)}. ${month(toDate)}. ${toDate.getUTCFullYear()}`;
  if (sameYear) return `${day(fromDate)}. ${month(fromDate)}. – ${day(toDate)}. ${month(toDate)}. ${toDate.getUTCFullYear()}`;
  return `${day(fromDate)}. ${month(fromDate)}. ${fromDate.getUTCFullYear()} – ${day(toDate)}. ${month(toDate)}. ${toDate.getUTCFullYear()}`;
}

export function hours(value: number): string {
  return value.toLocaleString('cs-CZ', { maximumFractionDigits: 2 });
}

export type DailyHoursState = 'green' | 'amber' | 'red';

export function dailyHoursState(value: number): DailyHoursState {
  if (value > 24) return 'red';
  if (value >= 20) return 'amber';
  return 'green';
}

export function dailyHoursProgress(value: number): number {
  return Math.min(Math.max(value, 0), 24) / 24 * 100;
}

export function calculatedHours(start: string, end: string): number | null {
  if (!start || !end) return null;
  const [startHour, startMinute] = start.split(':').map(Number);
  const [endHour, endMinute] = end.split(':').map(Number);
  const minutes = (endHour * 60 + endMinute) - (startHour * 60 + startMinute);
  return minutes <= 0 ? null : Math.round(minutes / 60 * 100) / 100;
}
