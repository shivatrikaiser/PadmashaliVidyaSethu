import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:padmashali_vidya_setu/core/api/api_client.dart';
import 'package:padmashali_vidya_setu/core/storage/token_storage.dart';
import 'package:padmashali_vidya_setu/l10n/generated/app_localizations.dart';
import 'package:padmashali_vidya_setu/models/feed_models.dart';
import 'package:padmashali_vidya_setu/providers/providers.dart';
import 'package:padmashali_vidya_setu/repositories/repositories.dart';
import 'package:padmashali_vidya_setu/routing/routes.dart';
import 'package:padmashali_vidya_setu/screens/home/feed_widgets.dart';
import 'package:padmashali_vidya_setu/theme/app_theme.dart';

import '../helpers.dart';

class _FakeFeedRepository extends FeedRepository {
  _FakeFeedRepository(this.value)
    : super(ApiClient(baseUrl: 'http://test.invalid', tokenStorage: MemoryTokenStorage(), onSessionExpired: () {}));
  final Feed value;
  int loads = 0;

  @override
  Future<Feed> feed() async {
    loads++;
    return value;
  }
}

FeedPost _post(int id, String title, {OpportunityCategory? category, String? link, DateTime? expiry}) => FeedPost(
  id: id,
  category: category,
  title: title,
  body: 'Details for $title.\nSecond line.',
  linkUrl: link,
  publishDate: DateTime(2026, 11, 20),
  expiryDate: expiry,
);

Future<_FakeFeedRepository> _pump(WidgetTester tester, Feed feed) async {
  tester.view.physicalSize = const Size(1080, 4800);
  tester.view.devicePixelRatio = 2.75;
  addTearDown(tester.view.reset);

  final repo = _FakeFeedRepository(feed);
  final router = GoRouter(
    initialLocation: '/home',
    routes: [
      GoRoute(
        path: '/home',
        builder: (_, _) => Scaffold(
          body: ListView(
            children: const [
              FeedCard(section: FeedSection.notifications),
              FeedCard(section: FeedSection.announcements),
              FeedCard(section: FeedSection.opportunities),
            ],
          ),
        ),
      ),
      GoRoute(
        path: Routes.feedPattern,
        builder: (_, state) => FeedListScreen(section: FeedSection.byName(state.pathParameters['section']!)!),
      ),
    ],
  );
  await tester.pumpWidget(
    ProviderScope(
      overrides: [...testOverrides(), feedRepositoryProvider.overrideWithValue(repo)],
      child: MaterialApp.router(
        theme: AppTheme.light(),
        routerConfig: router,
        localizationsDelegates: const [
          AppLocalizations.delegate,
          GlobalMaterialLocalizations.delegate,
          GlobalWidgetsLocalizations.delegate,
          GlobalCupertinoLocalizations.delegate,
        ],
        supportedLocales: AppLocalizations.supportedLocales,
      ),
    ),
  );
  await tester.pumpAndSettle();
  return repo;
}

void main() {
  test('feed JSON: notification times are UTC, categories and dates are read', () {
    final feed = Feed.fromJson({
      'notifications': [
        {'id': 1, 'title': 'T', 'body': 'B', 'sentDate': '2026-11-26T13:56:00.123'},
      ],
      'announcements': <Object?>[],
      'opportunities': [
        {
          'id': 5,
          'category': 'scholarship',
          'title': 'Merit',
          'body': 'Apply',
          'linkUrl': 'https://example.org',
          'publishDate': '2026-11-20',
          'expiryDate': '2026-11-30',
        },
        {'id': 6, 'category': 'something-new', 'title': 'X', 'body': 'Y', 'publishDate': '2026-11-20'},
      ],
    });
    expect(feed.notifications.single.sentDate, DateTime.utc(2026, 11, 26, 13, 56, 0, 123));
    expect(feed.opportunities.first.category, OpportunityCategory.scholarship);
    expect(feed.opportunities.first.expiryDate, DateTime(2026, 11, 30));
    // A category the app does not know yet still shows (as "Opportunity").
    expect(feed.opportunities.last.category, OpportunityCategory.other);
    expect(feed.opportunities.last.expiryDate, isNull);
  });

  testWidgets('empty lists show what will appear there', (tester) async {
    await _pump(tester, const Feed());
    expect(find.text('No notifications yet.'), findsOneWidget);
    expect(find.text('Updates from the Sangha will appear here.'), findsOneWidget);
    expect(find.text('Scholarships, training and jobs will appear here.'), findsOneWidget);
  });

  testWidgets('a card shows the newest three; "See all" lists everything', (tester) async {
    await _pump(
      tester,
      Feed(
        notifications: [
          FeedNotification(id: 1, title: 'KEA exam dates', body: 'Apply by 30 Nov.', sentDate: DateTime.utc(2026, 11, 26, 8)),
        ],
        announcements: [for (var i = 1; i <= 4; i++) _post(i, 'News $i')],
      ),
    );
    expect(find.text('KEA exam dates'), findsOneWidget);
    expect(find.text('News 1'), findsOneWidget);
    expect(find.text('News 3'), findsOneWidget);
    expect(find.text('News 4'), findsNothing);
    expect(find.byKey(const Key('feedSeeAll-notifications')), findsNothing);

    await tester.tap(find.byKey(const Key('feedSeeAll-announcements')));
    await tester.pumpAndSettle();
    expect(find.text('Announcements'), findsOneWidget); // app bar
    for (var i = 1; i <= 4; i++) {
      expect(find.text('News $i'), findsOneWidget);
    }
  });

  testWidgets('tapping an opportunity shows the full text, category, last date and link', (tester) async {
    await _pump(
      tester,
      Feed(
        opportunities: [
          _post(9, 'Merit scholarship', category: OpportunityCategory.scholarship, link: 'https://example.org/apply', expiry: DateTime(2026, 11, 30)),
        ],
      ),
    );
    expect(find.text('Scholarship · Last date: 30 Nov 2026'), findsOneWidget);

    await tester.tap(find.text('Merit scholarship'));
    await tester.pumpAndSettle();
    final sheet = find.byKey(const Key('feedItemSheet'));
    expect(sheet, findsOneWidget);
    expect(find.descendant(of: sheet, matching: find.text('Details for Merit scholarship.\nSecond line.')), findsOneWidget);
    expect(find.descendant(of: sheet, matching: find.text('Scholarship')), findsOneWidget);
    expect(find.descendant(of: sheet, matching: find.textContaining('Last date: 30 Nov 2026')), findsOneWidget);
    expect(find.byKey(const Key('feedOpenLink')), findsOneWidget);
  });

  testWidgets('no link: no "Open link" button', (tester) async {
    await _pump(tester, Feed(announcements: [_post(3, 'Meeting')]));
    await tester.tap(find.text('Meeting'));
    await tester.pumpAndSettle();
    expect(find.byKey(const Key('feedItemSheet')), findsOneWidget);
    expect(find.byKey(const Key('feedOpenLink')), findsNothing);
  });
}
