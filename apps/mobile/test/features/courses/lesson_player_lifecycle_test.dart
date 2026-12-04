import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:mobile/core/services/sound_service.dart';
import 'package:mobile/features/courses/presentation/screens/lesson_player_screen.dart';
import 'package:mobile/features/learning/presentation/providers/course_learning_provider.dart';
import 'package:mobile/features/learning/presentation/providers/download_provider.dart';
import 'package:mobile/features/learning/presentation/providers/enrollment_provider.dart';
import 'package:mobile/l10n/app_localizations.dart';
import 'package:provider/provider.dart';
import 'package:shared_preferences/shared_preferences.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('LessonPlayerScreen & SoundService Lifecycle Tests', () {
    test('SoundService singleton reuses player and disposes cleanly', () async {
      final s1 = SoundService();
      final s2 = SoundService();
      expect(identical(s1, s2), isTrue);
      expect(() => s1.dispose(), returnsNormally);
    });

    testWidgets('LessonPlayerScreen mounts and disposes without pending timer or controller leaks', (
      WidgetTester tester,
    ) async {
      SharedPreferences.setMockInitialValues({});

      await tester.pumpWidget(
        MultiProvider(
          providers: [
            ChangeNotifierProvider(create: (_) => CourseLearningProvider()),
            ChangeNotifierProvider(create: (_) => EnrollmentProvider()),
            ChangeNotifierProvider(create: (_) => DownloadProvider()),
          ],
          child: const MaterialApp(
            localizationsDelegates: AppLocalizations.localizationsDelegates,
            supportedLocales: AppLocalizations.supportedLocales,
            locale: Locale('en'),
            home: LessonPlayerScreen(courseId: null, initialLectureId: null),
          ),
        ),
      );

      await tester.pump(const Duration(milliseconds: 200));
      expect(find.byType(LessonPlayerScreen), findsOneWidget);

      // Unmount immediately to verify timers, AnimationController, TabController,
      // and ValueNotifier<double> are disposed cleanly without setState after dispose.
      await tester.pumpWidget(const SizedBox.shrink());
      await tester.pump(const Duration(seconds: 4));

      expect(tester.takeException(), isNull);
    });
  });
}
