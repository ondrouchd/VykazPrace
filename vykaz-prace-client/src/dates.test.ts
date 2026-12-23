import { describe, expect, it } from 'vitest';
import { calculatedHours, dailyHoursProgress, dailyHoursState, decemberToToday, formatDate, formatMonth, formatWeekday, formatWeekRange, groupByDate, groupByMonth, groupByWeek, groupWeeksByMonth, hours, monthRange } from './dates';

describe('Czech report dates and hours', () => {
  it('uses the entire leap-year month', () => {
    expect(monthRange('2024-02')).toEqual({ from: '2024-02-01', to: '2024-02-29' });
    expect(monthRange('2025-02').to).toBe('2025-02-28');
    expect(monthRange('2026-12').to).toBe('2026-12-31');
  });
  it('formats Czech date and decimal hours', () => {
    expect(formatDate('2026-10-27')).toContain('27.');
    expect(formatWeekday('2026-11-09')).toBe('pondělí');
    expect(formatWeekday('2026-11-15')).toBe('neděle');
    expect(formatMonth('2026-11')).toBe('Listopad 2026');
    expect(hours(1.25)).toBe('1,25');
    expect(hours(8)).toBe('8');
  });
  it('starts task reports on December 1 through today', () => {
    expect(decemberToToday('2026-12-17')).toEqual({ from: '2026-12-01', to: '2026-12-17' });
    expect(decemberToToday('2027-03-10')).toEqual({ from: '2026-12-01', to: '2027-03-10' });
  });

  it('groups entries by date and orders each day from earliest start time to latest', () => {
    const entries = [
      { id: 'evening', date: '2026-11-10', startTime: '18:30:00' },
      { id: 'late', date: '2026-11-09', startTime: '16:00:00' },
      { id: 'morning', date: '2026-11-09', startTime: '08:00:00' },
      { id: 'untimed', date: '2026-11-09', startTime: null },
    ];
    expect(groupByDate(entries)).toEqual([
      { date: '2026-11-10', items: [{ id: 'evening', date: '2026-11-10', startTime: '18:30:00' }] },
      { date: '2026-11-09', items: [
        { id: 'morning', date: '2026-11-09', startTime: '08:00:00' },
        { id: 'late', date: '2026-11-09', startTime: '16:00:00' },
        { id: 'untimed', date: '2026-11-09', startTime: null },
      ] },
    ]);
    const ascending = groupByDate(entries, 'asc');
    expect(ascending.map(group => group.date)).toEqual(['2026-11-09', '2026-11-10']);
    expect(ascending[0].items.map(entry => entry.id)).toEqual(['morning', 'late', 'untimed']);
    expect(entries.map(entry => entry.id)).toEqual(['evening', 'late', 'morning', 'untimed']);
  });

  it('groups visible days by month in the current date order, repeating a month for independently paged results', () => {
    const entries = [
      { id: 'november-late', date: '2026-11-30', startTime: '10:00:00' },
      { id: 'october', date: '2026-10-31', startTime: '09:00:00' },
      { id: 'november-early', date: '2026-11-01', startTime: '08:00:00' },
    ];
    const descending = groupByMonth(groupByDate(entries, 'desc'));
    expect(descending.map(group => [group.month, group.days.map(day => day.date)])).toEqual([
      ['2026-11', ['2026-11-30', '2026-11-01']],
      ['2026-10', ['2026-10-31']],
    ]);
    expect(groupByMonth(groupByDate(entries, 'asc')).map(group => group.month)).toEqual([
      '2026-10', '2026-11',
    ]);
    expect(groupByMonth(groupByDate([entries[0]])).map(group => group.month)).toEqual(['2026-11']);
    expect(groupByMonth(groupByDate([entries[2]])).map(group => group.month)).toEqual(['2026-11']);
  });

  it('groups visible days into Monday-Sunday weeks across month and year boundaries', () => {
    const entries = [
      { date: '2027-01-03' },
      { date: '2026-12-31' },
      { date: '2026-12-28' },
      { date: '2026-12-27' },
    ];
    const weeks = groupByWeek(groupByDate(entries, 'asc'));
    expect(weeks.map(week => [week.from, week.to])).toEqual([
      ['2026-12-21', '2026-12-27'],
      ['2026-12-28', '2027-01-03'],
    ]);
    expect(formatWeekRange('2026-12-28', '2027-01-03')).toBe('28. 12. 2026 – 03. 01. 2027');
    expect(formatWeekRange('2026-11-30', '2026-12-06')).toBe('30. 11. – 06. 12. 2026');
  });

  it('keeps a visible day under the month containing its week Monday', () => {
    const weeks = groupByWeek(groupByDate([{ date: '2027-01-03' }]));
    const months = groupWeeksByMonth(weeks);
    expect(months.map(month => [month.month, month.weeks.flatMap(week => week.days.map(day => day.date))]))
      .toEqual([['2026-12', ['2027-01-03']]]);
  });

  it('calculates same-day working time to two decimal hours', () => {
    expect(calculatedHours('08:15', '09:30')).toBe(1.25);
    expect(calculatedHours('08:10', '08:40')).toBe(0.5);
    expect(calculatedHours('15:00', '14:00')).toBeNull();
    expect(calculatedHours('', '14:00')).toBeNull();
  });

  it('colors the daily hours limit and caps the visual dial at one full circle', () => {
    expect(dailyHoursState(8.5)).toBe('green');
    expect(dailyHoursState(19.99)).toBe('green');
    expect(dailyHoursState(20)).toBe('amber');
    expect(dailyHoursState(24)).toBe('amber');
    expect(dailyHoursState(24.01)).toBe('red');
    expect(dailyHoursProgress(12)).toBe(50);
    expect(dailyHoursProgress(24)).toBe(100);
    expect(dailyHoursProgress(26)).toBe(100);
  });
});
