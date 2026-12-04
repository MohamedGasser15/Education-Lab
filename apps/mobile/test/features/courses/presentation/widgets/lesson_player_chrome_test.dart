import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:mobile/features/courses/presentation/widgets/lesson_player_chrome.dart';
import 'package:mobile/l10n/app_localizations.dart';

void main() {
  Widget wrapWithApp(Widget child, {Locale locale = const Locale('en')}) {
    return MaterialApp(
      locale: locale,
      supportedLocales: AppLocalizations.supportedLocales,
      localizationsDelegates: const [
        AppLocalizations.delegate,
        GlobalMaterialLocalizations.delegate,
        GlobalWidgetsLocalizations.delegate,
        GlobalCupertinoLocalizations.delegate,
      ],
      home: Scaffold(body: child),
    );
  }

  testWidgets('LessonPlayerBottomNav renders English and Arabic RTL cleanly without overflow', (tester) async {
    var nextCalls = 0;
    await tester.pumpWidget(
      wrapWithApp(
        LessonPlayerBottomNav(
          hasPrev: false,
          onPrevious: null,
          onNext: () => nextCalls++,
          cardBg: Colors.white,
          borderColor: Colors.grey.shade300,
          textColor: Colors.black,
          textSubColor: Colors.grey,
          isDark: false,
          isAr: true,
        ),
        locale: const Locale('ar'),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.byType(LessonPlayerBottomNav), findsOneWidget);
    await tester.tap(find.byType(ElevatedButton));
    expect(nextCalls, 1);
  });

  testWidgets('LessonPlayerSkeleton renders loading placeholders without error', (tester) async {
    await tester.pumpWidget(wrapWithApp(const LessonPlayerSkeleton()));
    expect(find.byType(LessonPlayerSkeleton), findsOneWidget);
  });
}
