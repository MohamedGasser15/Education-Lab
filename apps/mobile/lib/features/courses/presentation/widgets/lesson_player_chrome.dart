import 'package:flutter/material.dart';
import 'package:mobile/core/theme/app_colors.dart';
import 'package:mobile/core/extensions/localization_ext.dart';
import 'package:mobile/core/widgets/app_button.dart';
import 'package:mobile/core/widgets/skeleton/app_skeleton.dart';

class LessonPlayerBottomNav extends StatelessWidget {
  final bool hasPrev;
  final VoidCallback? onPrevious;
  final VoidCallback onNext;
  final Color cardBg;
  final Color borderColor;
  final Color textColor;
  final Color textSubColor;
  final bool isDark;
  final bool isAr;

  const LessonPlayerBottomNav({
    super.key,
    required this.hasPrev,
    required this.onPrevious,
    required this.onNext,
    required this.cardBg,
    required this.borderColor,
    required this.textColor,
    required this.textSubColor,
    required this.isDark,
    required this.isAr,
  });

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
      decoration: BoxDecoration(
        color: cardBg,
        border: Border(top: BorderSide(color: borderColor, width: 1)),
        boxShadow: [
          BoxShadow(
            color: Colors.black.withValues(alpha: isDark ? 0.25 : 0.04),
            blurRadius: 10,
            offset: const Offset(0, -3),
          ),
        ],
      ),
      child: SafeArea(
        top: false,
        child: Row(
          children: [
            Expanded(
              child: Opacity(
                opacity: hasPrev ? 1.0 : 0.45,
                child: SizedBox(
                  height: 44,
                  child: OutlinedButton(
                    onPressed: hasPrev ? onPrevious : null,
                    style: OutlinedButton.styleFrom(
                      foregroundColor: textColor,
                      backgroundColor: isDark
                          ? AppColors.darkBackground
                          : const Color(0xFFF8FAFC),
                      side: BorderSide(color: borderColor),
                      shape: RoundedRectangleBorder(
                        borderRadius: BorderRadius.circular(12),
                      ),
                      padding: const EdgeInsets.symmetric(horizontal: 12),
                      elevation: 0,
                    ),
                    child: Row(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        Icon(
                          isAr
                              ? Icons.arrow_forward_ios_rounded
                              : Icons.arrow_back_ios_new_rounded,
                          size: 14,
                          color: hasPrev ? textColor : textSubColor,
                        ),
                        const SizedBox(width: 6),
                        Text(
                          context.loc.playerPreviousLesson,
                          style: TextStyle(
                            fontSize: 12.5,
                            fontWeight: FontWeight.bold,
                            fontFamily: 'Tajawal',
                            color: hasPrev ? textColor : textSubColor,
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
            const SizedBox(width: 12),
            Expanded(
              child: AppButton(
                text: context.loc.playerNextLesson,
                height: 44,
                fontSize: 12.5,
                borderRadius: 12,
                icon: isAr
                    ? Icons.arrow_back_ios_new_rounded
                    : Icons.arrow_forward_ios_rounded,
                onPressed: onNext,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class LessonPlayerSkeleton extends StatelessWidget {
  const LessonPlayerSkeleton({super.key});

  @override
  Widget build(BuildContext context) {
    return AppSkeleton(
      child: Column(
        children: [
          const SkeletonBox(
            width: double.infinity,
            height: 210,
            borderRadius: 0,
          ),
          Padding(
            padding: const EdgeInsets.all(16),
            child: Column(
              children: List.generate(
                4,
                (index) => const Padding(
                  padding: EdgeInsets.only(bottom: 12),
                  child: SkeletonBox(
                    width: double.infinity,
                    height: 60,
                    borderRadius: 10,
                  ),
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
