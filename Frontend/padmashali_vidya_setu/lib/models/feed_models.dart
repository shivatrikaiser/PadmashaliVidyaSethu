import 'master_data_item.dart';

/// The API stores UTC times and sends them without an offset ("2026-11-26T13:56:00.123"): read them as UTC.
DateTime _utc(Object? value) {
  final text = value! as String;
  final hasOffset = text.endsWith('Z') || RegExp(r'[+-]\d\d:\d\d$').hasMatch(text);
  return DateTime.parse(hasOffset ? text : '${text}Z');
}

DateTime _date(Object? value) => DateTime.parse(value! as String);

/// The home screen lists (`GET /api/v1/feed`), each newest first.
class Feed {
  const Feed({this.notifications = const [], this.announcements = const [], this.opportunities = const []});

  /// Push notifications sent in the last 30 days.
  final List<FeedNotification> notifications;

  /// News from the Sangha showing today.
  final List<FeedPost> announcements;

  /// Scholarships, training, jobs showing today.
  final List<FeedPost> opportunities;

  factory Feed.fromJson(Object? json) {
    final m = json! as Json;
    List<T> list<T>(String key, T Function(Object?) parse) =>
        ((m[key] as List<Object?>?) ?? const []).map(parse).toList();
    return Feed(
      notifications: list('notifications', FeedNotification.fromJson),
      announcements: list('announcements', FeedPost.fromJson),
      opportunities: list('opportunities', FeedPost.fromJson),
    );
  }
}

/// A push notification sent from the admin portal.
class FeedNotification {
  const FeedNotification({required this.id, required this.title, required this.body, required this.sentDate});

  final int id;
  final String title;
  final String body;

  /// UTC; show with `.toLocal()`.
  final DateTime sentDate;

  factory FeedNotification.fromJson(Object? json) {
    final m = json! as Json;
    return FeedNotification(
      id: m['id']! as int,
      title: m['title']! as String,
      body: m['body']! as String,
      sentDate: _utc(m['sentDate']),
    );
  }
}

/// Opportunity categories, as the API sends them.
enum OpportunityCategory { scholarship, training, job, other }

/// An announcement or opportunity written in the admin portal.
class FeedPost {
  const FeedPost({
    required this.id,
    this.category,
    required this.title,
    required this.body,
    this.linkUrl,
    required this.publishDate,
    this.expiryDate,
  });

  final int id;

  /// Opportunities only.
  final OpportunityCategory? category;
  final String title;

  /// Plain text with line breaks.
  final String body;

  /// "Open link" (details or application form); null when there is none.
  final String? linkUrl;
  final DateTime publishDate;

  /// Last day it shows (e.g. the last date to apply); null = no end date.
  final DateTime? expiryDate;

  factory FeedPost.fromJson(Object? json) {
    final m = json! as Json;
    final category = m['category'] as String?;
    return FeedPost(
      id: m['id']! as int,
      category: category == null
          ? null
          : OpportunityCategory.values.firstWhere((c) => c.name == category, orElse: () => OpportunityCategory.other),
      title: m['title']! as String,
      body: m['body']! as String,
      linkUrl: m['linkUrl'] as String?,
      publishDate: _date(m['publishDate']),
      expiryDate: m['expiryDate'] == null ? null : _date(m['expiryDate']),
    );
  }
}
