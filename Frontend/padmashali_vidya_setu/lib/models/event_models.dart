import 'master_data_item.dart';

DateTime _date(Object? value) => DateTime.parse(value! as String);

/// An event as one member sees it: only the groups that fit the member's age (on [ageAsOnDate]) and gender.
class MemberEvent {
  const MemberEvent({
    required this.eventId,
    required this.code,
    required this.title,
    this.description,
    this.venue,
    required this.eventDate,
    required this.ageAsOnDate,
    required this.registrationOpensDate,
    required this.registrationClosesDate,
    required this.maxGroupsPerMember,
    required this.age,
    required this.isRegistrationOpen,
    required this.groups,
    this.registration,
    this.quiz,
  });

  final int eventId;
  final String code;
  final String title;
  final String? description;
  final String? venue;
  final DateTime eventDate;
  final DateTime ageAsOnDate;
  final DateTime registrationOpensDate;
  final DateTime registrationClosesDate;
  final int maxGroupsPerMember;

  /// The member's age on [ageAsOnDate].
  final int age;

  /// Registering, changing groups and cancelling are possible today.
  final bool isRegistrationOpen;
  final List<EventGroupOption> groups;
  final MyEventRegistration? registration;

  /// Quiz events (powered by IQ Explore) only.
  final MemberQuiz? quiz;

  bool get isRegistered => registration != null;

  /// Registration opens later (not yet closed).
  bool get opensLater => !isRegistrationOpen && DateTime.now().isBefore(registrationOpensDate);

  factory MemberEvent.fromJson(Object? json) {
    final m = json! as Json;
    return MemberEvent(
      eventId: m['eventId']! as int,
      code: m['code']! as String,
      title: m['title']! as String,
      description: m['description'] as String?,
      venue: m['venue'] as String?,
      eventDate: _date(m['eventDate']),
      ageAsOnDate: _date(m['ageAsOnDate']),
      registrationOpensDate: _date(m['registrationOpensDate']),
      registrationClosesDate: _date(m['registrationClosesDate']),
      maxGroupsPerMember: m['maxGroupsPerMember']! as int,
      age: m['age']! as int,
      isRegistrationOpen: m['isRegistrationOpen']! as bool,
      groups: (m['groups']! as List<Object?>).map(EventGroupOption.fromJson).toList(growable: false),
      registration: m['registration'] == null ? null : MyEventRegistration.fromJson(m['registration']),
      quiz: m['quiz'] == null ? null : MemberQuiz.fromJson(m['quiz']),
    );
  }

  static List<MemberEvent> listFromJson(Object? json) =>
      (json! as List<Object?>).map(MemberEvent.fromJson).toList(growable: false);
}

class EventGroupOption {
  const EventGroupOption({
    required this.id,
    required this.name,
    required this.minAge,
    required this.maxAge,
    this.gender,
    required this.isFull,
    this.hasQuiz = false,
  });

  final int id;
  final String name;
  final int minAge;
  final int maxAge;

  /// Null = open to everyone.
  final String? gender;
  final bool isFull;

  /// Quiz events: the group's quiz is set up, so its members can play.
  final bool hasQuiz;

  factory EventGroupOption.fromJson(Object? json) {
    final m = json! as Json;
    return EventGroupOption(
      id: m['id']! as int,
      name: m['name']! as String,
      minAge: m['minAge']! as int,
      maxAge: m['maxAge']! as int,
      gender: m['gender'] as String?,
      isFull: m['isFull']! as bool,
      hasQuiz: m['hasQuiz'] as bool? ?? false,
    );
  }
}

class MyEventRegistration {
  const MyEventRegistration({required this.registrationNumber, required this.groupIds, required this.groupNames});

  final String registrationNumber;
  final List<int> groupIds;
  final List<String> groupNames;

  factory MyEventRegistration.fromJson(Object? json) {
    final m = json! as Json;
    return MyEventRegistration(
      registrationNumber: m['registrationNumber']! as String,
      groupIds: (m['groupIds']! as List<Object?>).cast<int>(),
      groupNames: (m['groupNames']! as List<Object?>).cast<String>(),
    );
  }
}

/// Shown on the "Registered" screen.
class EventRegistrationResult {
  const EventRegistrationResult({
    required this.registrationNumber,
    required this.eventTitle,
    required this.eventDate,
    this.venue,
    required this.registrationId,
    required this.memberName,
    required this.groups,
  });

  final String registrationNumber;
  final String eventTitle;
  final DateTime eventDate;
  final String? venue;
  final String registrationId;
  final String memberName;
  final List<String> groups;

  factory EventRegistrationResult.fromJson(Object? json) {
    final m = json! as Json;
    return EventRegistrationResult(
      registrationNumber: m['registrationNumber']! as String,
      eventTitle: m['eventTitle']! as String,
      eventDate: _date(m['eventDate']),
      venue: m['venue'] as String?,
      registrationId: m['registrationId']! as String,
      memberName: m['memberName']! as String,
      groups: (m['groups']! as List<Object?>).cast<String>(),
    );
  }
}

/// When registered members play the quiz: everyone at the same time on the event date, from [startTime] to [endTime]
/// (India time, "HH:mm:ss").
class MemberQuiz {
  const MemberQuiz({required this.startTime, required this.endTime, required this.status, this.playsAsMobile});

  final String startTime;
  final String endTime;

  /// Upcoming, Live or Ended.
  final String status;

  /// The (masked) mobile number the member plays with, once they have played.
  final String? playsAsMobile;

  bool get isLive => status == 'Live';
  bool get isUpcoming => status == 'Upcoming';

  /// "10:00 AM" from "10:00:00".
  static String formatTime(String time) {
    final parts = time.split(':');
    final hour = int.parse(parts[0]);
    final minute = parts.length > 1 ? parts[1].padLeft(2, '0') : '00';
    final h12 = hour % 12 == 0 ? 12 : hour % 12;
    return '$h12:$minute ${hour < 12 ? 'AM' : 'PM'}';
  }

  factory MemberQuiz.fromJson(Object? json) {
    final m = json! as Json;
    return MemberQuiz(
      startTime: m['startTime']! as String,
      endTime: m['endTime']! as String,
      status: m['status']! as String,
      playsAsMobile: m['playsAsMobile'] as String?,
    );
  }
}

/// Open [playUrl] straight away: it signs the member in to the quiz once and soon expires.
class QuizSession {
  const QuizSession({required this.playUrl, required this.playsAsMobile});

  final String playUrl;
  final String playsAsMobile;

  factory QuizSession.fromJson(Object? json) {
    final m = json! as Json;
    return QuizSession(playUrl: m['playUrl']! as String, playsAsMobile: m['playsAsMobile']! as String);
  }
}
