abstract final class Routes {
  static const splash = '/';
  static const welcome = '/welcome';
  static const phone = '/phone';
  static const verify = '/verify';
  static const register = '/register';
  static const registrationComplete = '/register/complete';
  static const home = '/home';
  static const deleteAccount = '/account/delete';
  static const privacy = '/privacy';
  static const terms = '/terms';
  static const contact = '/contact';
  static const profilePattern = '/profile/:registrationId';
  static String profile(String registrationId) => '/profile/$registrationId';
  static const events = '/events';
  static const eventPattern = '/events/:eventId';
  static String event(int eventId) => '/events/$eventId';
  static const eventRegistered = '/events/registered';

  /// "See all" of a home screen list: notifications | announcements | opportunities.
  static const feedPattern = '/feed/:section';
  static String feed(String section) => '/feed/$section';

  /// Information pages (menu, legal links): open in every session state, signed in or not.
  static const information = {privacy, terms, contact};

  /// Reachable without signing in.
  static const public = {welcome, phone, verify, ...information};
}
