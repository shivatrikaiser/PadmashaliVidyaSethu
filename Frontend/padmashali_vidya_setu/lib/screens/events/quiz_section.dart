import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../core/api/api_exception.dart';
import '../../models/event_models.dart';
import '../../models/registration_draft.dart';
import '../../providers/providers.dart';
import '../../utils/l10n.dart';
import '../../widgets/common.dart';
import '../registration/widgets/member_mobile_field.dart';
import 'events_screen.dart';

/// Opens the quiz link (an in-app browser tab on phones, a new tab on the web). Replaced in tests.
final quizLauncherProvider = Provider<Future<void> Function(Uri)>(
  (ref) => (uri) async {
    if (!await launchUrl(uri, mode: LaunchMode.inAppBrowserView)) {
      await launchUrl(uri, mode: LaunchMode.externalApplication);
    }
  },
);

/// Quiz events (powered by IQ Explore): when the quiz runs - the same time for everyone - and, for a registered
/// member, "Start quiz" while it is live. Each member plays with their own mobile number: when the number is already
/// used by another member (e.g. family members sharing the account's number), the member is asked for their own
/// number, verified with a code.
class QuizSection extends ConsumerStatefulWidget {
  const QuizSection({super.key, required this.event, required this.registrationId, required this.memberName});
  final MemberEvent event;
  final String registrationId;
  final String memberName;

  @override
  ConsumerState<QuizSection> createState() => _QuizSectionState();
}

class _QuizSectionState extends ConsumerState<QuizSection> {
  int? _starting;
  String? _error;

  Future<void> _start(int groupId, {String? mobileNumber, String? mobileVerificationId}) async {
    final l10n = context.l10n;
    setState(() {
      _starting = groupId;
      _error = null;
    });
    try {
      final session = await ref
          .read(eventRepositoryProvider)
          .startQuiz(
            widget.registrationId,
            widget.event.eventId,
            groupId: groupId,
            mobileNumber: mobileNumber,
            mobileVerificationId: mobileVerificationId,
          );
      ref.invalidate(memberEventsProvider(widget.registrationId));
      await ref.read(quizLauncherProvider)(Uri.parse(session.playUrl));
    } on ApiException catch (e) {
      final mobileIssue = e.fieldErrors['mobileNumber'];
      if (mobileIssue != null && mounted) {
        setState(() => _starting = null);
        final draft = await _askForOwnMobile(mobileIssue);
        if (draft != null && mounted) {
          return _start(groupId, mobileNumber: draft.apiMobileNumber, mobileVerificationId: draft.mobileVerificationId);
        }
      } else if (mounted) {
        setState(() => _error = describeError(l10n, e));
      }
    } catch (e) {
      if (mounted) setState(() => _error = describeError(l10n, e));
    } finally {
      if (mounted) setState(() => _starting = null);
    }
  }

  /// The member's own mobile number, verified with a code; null when the member closes the sheet.
  Future<RegistrationDraft?> _askForOwnMobile(String reason) => showModalBottomSheet<RegistrationDraft>(
    context: context,
    isScrollControlled: true,
    showDragHandle: true,
    builder: (context) => _OwnMobileSheet(reason: reason, memberName: widget.memberName),
  );

  @override
  Widget build(BuildContext context) {
    final l10n = context.l10n;
    final theme = Theme.of(context);
    final event = widget.event;
    final quiz = event.quiz!;
    final registration = event.registration;
    final quizGroups = registration == null
        ? const <EventGroupOption>[]
        : event.groups.where((g) => g.hasQuiz && registration.groupIds.contains(g.id)).toList();
    final start = MemberQuiz.formatTime(quiz.startTime);
    final end = MemberQuiz.formatTime(quiz.endTime);

    return SectionCard(
      key: const Key('eventQuizCard'),
      title: l10n.quizTitle,
      icon: Icons.quiz_outlined,
      children: [
        Text(
          l10n.quizSchedule(eventDateFormat.format(event.eventDate), start, end),
          style: const TextStyle(fontWeight: FontWeight.w600),
        ),
        const SizedBox(height: 6),
        Text(l10n.quizSameTimeNote),
        if (quiz.playsAsMobile != null) ...[
          const SizedBox(height: 6),
          Text(
            l10n.quizPlaysAs(quiz.playsAsMobile!),
            key: const Key('quizPlaysAs'),
            style: TextStyle(color: theme.colorScheme.onSurfaceVariant),
          ),
        ],
        const SizedBox(height: 12),
        if (registration == null)
          InfoNote(text: l10n.quizRegisterFirst)
        else if (quiz.isUpcoming)
          InfoNote(icon: Icons.schedule, text: l10n.quizStartsAt(start))
        else if (!quiz.isLive)
          InfoNote(icon: Icons.flag_outlined, text: l10n.quizEnded)
        else if (quizGroups.isEmpty)
          InfoNote(text: l10n.quizNotReady)
        else
          for (final g in quizGroups) ...[
            PrimaryButton(
              key: Key('quizStart-${g.id}'),
              label: quizGroups.length == 1 ? l10n.quizStart : '${l10n.quizStart} · ${g.name}',
              icon: Icons.play_arrow,
              loading: _starting == g.id,
              onPressed: _starting == null ? () => _start(g.id) : null,
            ),
            const SizedBox(height: 8),
          ],
        if (_error != null) ...[const SizedBox(height: 8), ErrorBanner(message: _error!)],
      ],
    );
  }
}

class _OwnMobileSheet extends StatefulWidget {
  const _OwnMobileSheet({required this.reason, required this.memberName});
  final String reason;
  final String memberName;

  @override
  State<_OwnMobileSheet> createState() => _OwnMobileSheetState();
}

class _OwnMobileSheetState extends State<_OwnMobileSheet> {
  final _draft = RegistrationDraft();

  @override
  Widget build(BuildContext context) {
    final l10n = context.l10n;
    return Padding(
      padding: EdgeInsets.fromLTRB(16, 0, 16, 16 + MediaQuery.viewInsetsOf(context).bottom),
      child: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text(l10n.quizOwnMobileTitle(widget.memberName), style: Theme.of(context).textTheme.titleMedium),
            const SizedBox(height: 8),
            Text(widget.reason, key: const Key('quizMobileReason')),
            const SizedBox(height: 16),
            MemberMobileField(draft: _draft, onChanged: () => setState(() {})),
            const SizedBox(height: 16),
            PrimaryButton(
              key: const Key('quizOwnMobileContinue'),
              label: l10n.quizStart,
              icon: Icons.play_arrow,
              onPressed: _draft.mobileIsVerified ? () => Navigator.pop(context, _draft) : null,
            ),
          ],
        ),
      ),
    );
  }
}
