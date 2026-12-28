/// Arabic date, time, and duration formatters (Africa/Cairo local display).
abstract final class ArabicFormatters {
  static const List<String> _weekdays = [
    'الاثنين',
    'الثلاثاء',
    'الأربعاء',
    'الخميس',
    'الجمعة',
    'السبت',
    'الأحد',
  ];

  static const List<String> _months = [
    'يناير',
    'فبراير',
    'مارس',
    'أبريل',
    'مايو',
    'يونيو',
    'يوليو',
    'أغسطس',
    'سبتمبر',
    'أكتوبر',
    'نوفمبر',
    'ديسمبر',
  ];

  static String weekday(DateTime date) => _weekdays[date.weekday - 1];

  static String monthName(int month) => _months[month - 1];

  static String shortDate(DateTime date) =>
      '${date.day} ${_months[date.month - 1]}';

  static String fullDate(DateTime date) =>
      '${weekday(date)}، ${date.day} ${_months[date.month - 1]} ${date.year}';

  static String dateKey(DateTime date) =>
      '${date.year}-${date.month.toString().padLeft(2, '0')}-${date.day.toString().padLeft(2, '0')}';

  static DateTime dateOnly(DateTime dt) => DateTime(dt.year, dt.month, dt.day);

  static bool isSameDay(DateTime a, DateTime b) =>
      a.year == b.year && a.month == b.month && a.day == b.day;

  /// Formats 24h time to clear Arabic AM/PM string (e.g. 09:00 -> 9:00 ص, 00:00 -> 12:00 ص).
  static String time12h(DateTime dt) {
    final hour = dt.hour;
    final minute = dt.minute.toString().padLeft(2, '0');
    if (hour == 0) return '12:$minute ص';
    if (hour < 12) return '$hour:$minute ص';
    if (hour == 12) return '12:$minute م';
    return '${hour - 12}:$minute م';
  }

  static String timeRange(DateTime start, DateTime end) {
    final endLabel = (end.hour == 0 && end.minute == 0)
        ? '12:00 ص (الغد)'
        : time12h(end);
    return '${time12h(start)} – $endLabel';
  }

  static String durationArabic(Duration d) {
    final hours = d.inHours;
    final mins = d.inMinutes % 60;
    if (hours > 0 && mins > 0) return '$hours س $mins د';
    if (hours > 0) return '$hours ساعات';
    return '$mins دقيقة';
  }

  static String relativeTime(DateTime dt, DateTime now) {
    final diff = now.difference(dt);
    if (diff.inMinutes < 1) return 'الآن';
    if (diff.inMinutes < 60) return 'منذ ${diff.inMinutes} دقيقة';
    if (diff.inHours < 24) return 'منذ ${diff.inHours} ساعة';
    return shortDate(dt);
  }
}
