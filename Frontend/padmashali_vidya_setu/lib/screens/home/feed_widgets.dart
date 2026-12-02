import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:intl/intl.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../l10n/generated/app_localizations.dart';
import '../../models/feed_models.dart';
import '../../providers/providers.dart';
import '../../routing/routes.dart';
import '../../utils/l10n.dart';
import '../../widgets/common.dart';

/// The three home screen lists, each from `GET /api/v1/feed`.
enum FeedSection {
  notifications(Icons.notifications_outlined),
  announcements(Icons.campaign_outlined),
  opportunities(Icons.workspace_premium_outlined);

  const FeedSection(this.icon);
  final IconData icon;

  String title(AppLocalizations l10n) => switch (this) {
    notifications => l10n.notifications,
    announcements => l10n.announcements,
    opportunities => l10n.opportunities,
  };

  String empty(AppLocalizations l10n) => switch (this) {
    notifications => l10n.noNotifications,
    announcements => l10n.noAnnouncements,
    opportunities => l10n.noOpportunities,
  };

  List<FeedItem> items(Feed feed) => switch (this) {
    notifications => [for (final n in feed.notifications) FeedItem.notification(n)],
    announcements => [for (final p in feed.announcements) FeedItem.post(p)],
    opportunities => [for (final p in feed.opportunities) FeedItem.post(p)],
  };

  static FeedSection? byName(String name) => values.where((s) => s.name == name).firstOrNull;
}

final _dayFormat = DateFormat('dd MMM yyyy');
final _timeFormat = DateFormat('dd MMM yyyy, h:mm a');

/// One row of any list, whatever it came from.
class FeedItem {
  const FeedItem({
    required this.key,
    required this.title,
    required this.body,
    required this.date,
    this.category,
    this.lastDate,
    this.linkUrl,
  });

  FeedItem.notification(FeedNotification n)
    : this(key: 'notification-${n.id}', title: n.title, body: n.body, date: _timeFormat.format(n.sentDate.toLocal()));

  FeedItem.post(FeedPost p)
    : this(
        key: 'post-${p.id}',
        title: p.title,
        body: p.body,
        date: _dayFormat.format(p.publishDate),
        category: p.category,
        lastDate: p.expiryDate == null ? null : _dayFormat.format(p.expiryDate!),
        linkUrl: p.linkUrl,
      );

  final String key;
  final String title;
  final String body;

  /// When it was sent / published, formatted.
  final String date;
  final OpportunityCategory? category;

  /// Opportunities: the last day it shows (e.g. last date to apply), formatted.
  final String? lastDate;
  final String? linkUrl;
}

String categoryLabel(AppLocalizations l10n, OpportunityCategory c) => switch (c) {
  OpportunityCategory.scholarship => l10n.categoryScholarship,
  OpportunityCategory.training => l10n.categoryTraining,
  OpportunityCategory.job => l10n.categoryJob,
  OpportunityCategory.other => l10n.categoryOther,
};

/// Home screen card: the newest [maxItems] items, "See all" when there are more; tap an item to read it.
class FeedCard extends ConsumerWidget {
  const FeedCard({super.key, required this.section, this.maxItems = 3});

  final FeedSection section;
  final int maxItems;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final l10n = context.l10n;
    final muted = TextStyle(color: Theme.of(context).colorScheme.onSurfaceVariant);
    final feed = ref.watch(feedProvider);
    final items = switch (feed) {
      AsyncData(:final value) => section.items(value),
      _ => const <FeedItem>[],
    };

    return SectionCard(
      key: Key('feedCard-${section.name}'),
      title: section.title(l10n),
      icon: section.icon,
      children: [
        if (feed.isLoading && !feed.hasValue)
          const Padding(padding: EdgeInsets.all(8), child: Center(child: CircularProgressIndicator()))
        else if (items.isEmpty)
          // Offline / server trouble: the empty text rather than an error on every card (pull down to retry).
          Text(section.empty(l10n), style: muted)
        else ...[
          for (final item in items.take(maxItems)) FeedTile(item: item),
          if (items.length > maxItems)
            Align(
              alignment: Alignment.centerLeft,
              child: TextButton(
                key: Key('feedSeeAll-${section.name}'),
                onPressed: () => context.push(Routes.feed(section.name)),
                child: Text(l10n.feedSeeAll(items.length)),
              ),
            ),
        ],
      ],
    );
  }
}

class FeedTile extends StatelessWidget {
  const FeedTile({super.key, required this.item});
  final FeedItem item;

  @override
  Widget build(BuildContext context) {
    final l10n = context.l10n;
    final theme = Theme.of(context);
    final details = [
      if (item.category != null) categoryLabel(l10n, item.category!),
      item.lastDate != null ? l10n.feedLastDate(item.lastDate!) : item.date,
    ].join(' · ');
    return ListTile(
      key: Key('feedItem-${item.key}'),
      contentPadding: EdgeInsets.zero,
      title: Text(item.title, maxLines: 2, overflow: TextOverflow.ellipsis),
      subtitle: Text(details, style: theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant)),
      trailing: const Icon(Icons.chevron_right),
      onTap: () => showFeedItem(context, item),
    );
  }
}

/// The whole list of one section ("See all").
class FeedListScreen extends ConsumerWidget {
  const FeedListScreen({super.key, required this.section});
  final FeedSection section;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final l10n = context.l10n;
    final feed = ref.watch(feedProvider);
    return Scaffold(
      appBar: AppBar(title: Text(section.title(l10n))),
      body: RefreshIndicator(
        onRefresh: () => ref.refresh(feedProvider.future),
        child: ListView(
          padding: EdgeInsets.zero,
          children: [
            ResponsiveBody(
              maxWidth: 720,
              child: feed.when(
                loading: () => const Padding(padding: EdgeInsets.all(32), child: Center(child: CircularProgressIndicator())),
                error: (e, _) => ErrorBanner(message: describeError(l10n, e), onRetry: () => ref.invalidate(feedProvider)),
                data: (f) {
                  final items = section.items(f);
                  if (items.isEmpty) return InfoNote(text: section.empty(l10n));
                  return Card(
                    child: Padding(
                      padding: const EdgeInsets.symmetric(horizontal: 16),
                      child: Column(
                        children: [
                          for (var i = 0; i < items.length; i++) ...[
                            if (i > 0) const Divider(height: 1),
                            FeedTile(item: items[i]),
                          ],
                        ],
                      ),
                    ),
                  );
                },
              ),
            ),
          ],
        ),
      ),
    );
  }
}

/// The full text of an item, with its link.
Future<void> showFeedItem(BuildContext context, FeedItem item) => showModalBottomSheet<void>(
  context: context,
  isScrollControlled: true,
  showDragHandle: true,
  builder: (context) {
    final l10n = context.l10n;
    final theme = Theme.of(context);
    final muted = theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant);
    return SafeArea(
      child: ConstrainedBox(
        constraints: BoxConstraints(maxHeight: MediaQuery.sizeOf(context).height * 0.85),
        child: SingleChildScrollView(
          key: const Key('feedItemSheet'),
          padding: const EdgeInsets.fromLTRB(24, 0, 24, 24),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              if (item.category != null)
                Align(
                  alignment: Alignment.centerLeft,
                  child: Chip(label: Text(categoryLabel(l10n, item.category!)), visualDensity: VisualDensity.compact),
                ),
              Text(item.title, style: theme.textTheme.titleLarge?.copyWith(fontWeight: FontWeight.w600)),
              const SizedBox(height: 4),
              Text(item.lastDate == null ? item.date : '${item.date} · ${l10n.feedLastDate(item.lastDate!)}', style: muted),
              const SizedBox(height: 16),
              SelectableText(item.body, style: theme.textTheme.bodyLarge),
              if (item.linkUrl != null) ...[
                const SizedBox(height: 20),
                Align(
                  alignment: Alignment.centerLeft,
                  child: FilledButton.icon(
                    key: const Key('feedOpenLink'),
                    onPressed: () => _open(context, item.linkUrl!),
                    icon: const Icon(Icons.open_in_new),
                    label: Text(l10n.feedOpenLink),
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  },
);

Future<void> _open(BuildContext context, String url) async {
  final uri = Uri.tryParse(url);
  var opened = false;
  try {
    opened = uri != null && await launchUrl(uri, mode: LaunchMode.externalApplication);
  } catch (_) {
    opened = false;
  }
  if (!opened && context.mounted) showSnack(context, context.l10n.feedLinkFailed);
}
