import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import 'package:mobile/core/extensions/localization_ext.dart';
import 'package:mobile/core/theme/app_colors.dart';
import 'package:mobile/core/utils/app_snackbar.dart';
import 'package:mobile/core/widgets/app_button.dart';
import 'package:mobile/core/widgets/app_network_image.dart';
import 'package:mobile/features/courses/data/models/course_details_model.dart';
import 'package:mobile/features/courses/presentation/screens/certificate_view_screen.dart';
import 'package:mobile/features/learning/presentation/providers/course_learning_provider.dart';
import 'package:mobile/features/learning/presentation/providers/download_provider.dart';

class LessonPlayerOverviewTab extends StatefulWidget {
  final CourseLearningProvider provider;
  final CourseDetailsModel course;
  final Color cardBg;
  final Color borderColor;
  final Color textColor;
  final Color textSubColor;
  final bool isDark;
  final bool isAr;
  final void Function(BuildContext, CourseLectureModel, DownloadProvider, bool, bool) onShowDownloadedLectureSheet;

  const LessonPlayerOverviewTab({
    super.key,
    required this.provider,
    required this.course,
    required this.cardBg,
    required this.borderColor,
    required this.textColor,
    required this.textSubColor,
    required this.isDark,
    required this.isAr,
    required this.onShowDownloadedLectureSheet,
  });

  @override
  State<LessonPlayerOverviewTab> createState() => _LessonPlayerOverviewTabState();
}

class _LessonPlayerOverviewTabState extends State<LessonPlayerOverviewTab> {
  bool _isDescriptionExpanded = false;

  @override
  Widget build(BuildContext context) {
    final provider = widget.provider;
    final course = widget.course;
    final cardBg = widget.cardBg;
    final borderColor = widget.borderColor;
    final textColor = widget.textColor;
    final textSubColor = widget.textSubColor;
    final isDark = widget.isDark;
    final isAr = widget.isAr;
    final lecture = provider.currentLecture;
    final section =
        (provider.currentSectionIndex >= 0 &&
            provider.currentSectionIndex < course.sections.length)
        ? course.sections[provider.currentSectionIndex]
        : null;

    final hasDescription =
        course.description.trim().isNotEmpty ||
        course.shortDescription.trim().isNotEmpty;
    final descriptionText = course.description.trim().isNotEmpty
        ? course.description.trim()
        : course.shortDescription.trim();

    return ListView(
      physics: const BouncingScrollPhysics(),
      padding: const EdgeInsets.all(16),
      children: [
        // 1. Current Lecture Context Header Card
        if (lecture != null) ...[
          Container(
            padding: const EdgeInsets.all(14),
            decoration: BoxDecoration(
              color: cardBg,
              borderRadius: BorderRadius.circular(14),
              border: Border.all(
                color: AppColors.primary.withValues(alpha: 0.25),
              ),
              boxShadow: [
                BoxShadow(
                  color: Colors.black.withValues(alpha: isDark ? 0.2 : 0.03),
                  blurRadius: 8,
                  offset: const Offset(0, 2),
                ),
              ],
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 8,
                        vertical: 3.5,
                      ),
                      decoration: BoxDecoration(
                        color: AppColors.primary.withValues(alpha: 0.12),
                        borderRadius: BorderRadius.circular(6),
                      ),
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Icon(
                            lecture.isArticle
                                ? Icons.article_rounded
                                : Icons.play_circle_filled_rounded,
                            color: AppColors.primary,
                            size: 13,
                          ),
                          const SizedBox(width: 4),
                          Text(
                            lecture.isArticle
                                ? context.loc.playerArticleBadge
                                : context.loc.playerVideoBadge,
                            style: const TextStyle(
                              fontSize: 10.5,
                              fontWeight: FontWeight.bold,
                              color: AppColors.primary,
                              fontFamily: 'Tajawal',
                            ),
                          ),
                        ],
                      ),
                    ),
                    if (section != null) ...[
                      const SizedBox(width: 8),
                      Expanded(
                        child: Text(
                          section.title,
                          style: TextStyle(
                            fontSize: 11,
                            color: textSubColor,
                            fontFamily: 'Tajawal',
                          ),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                    ],
                    const SizedBox(width: 6),
                    Text(
                      lecture.formattedDuration,
                      style: TextStyle(
                        fontSize: 11,
                        fontWeight: FontWeight.bold,
                        color: textSubColor,
                        fontFamily: 'Inter',
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 8),
                Text(
                  lecture.title,
                  style: TextStyle(
                    fontSize: 14.5,
                    fontWeight: FontWeight.bold,
                    color: textColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
                if (lecture.isVideo &&
                    lecture.videoUrl != null &&
                    lecture.videoUrl!.isNotEmpty) ...[
                  const SizedBox(height: 12),
                  Consumer<DownloadProvider>(
                    builder: (context, downloadProvider, _) {
                      final isDownloaded =
                          downloadProvider.isLectureDownloaded(lecture.id);
                      final isDownloading =
                          downloadProvider.isLectureDownloading(lecture.id);
                      final progress =
                          downloadProvider.getLectureProgress(lecture.id);

                      if (isDownloading) {
                        return Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 12,
                            vertical: 8,
                          ),
                          decoration: BoxDecoration(
                            color: AppColors.primary.withValues(alpha: 0.08),
                            borderRadius: BorderRadius.circular(10),
                            border: Border.all(
                              color: AppColors.primary.withValues(alpha: 0.2),
                            ),
                          ),
                          child: Row(
                            children: [
                              SizedBox(
                                width: 20,
                                height: 20,
                                child: CircularProgressIndicator(
                                  value: progress > 0 ? progress : null,
                                  strokeWidth: 2.5,
                                  color: AppColors.primary,
                                ),
                              ),
                              const SizedBox(width: 10),
                              Expanded(
                                child: Text(
                                  isAr
                                      ? 'ط¬ط§ط±ظٹ طھظ†ط²ظٹظ„ ط§ظ„ظپظٹط¯ظٹظˆ... ${(progress * 100).toStringAsFixed(0)}%'
                                      : 'Downloading video... ${(progress * 100).toStringAsFixed(0)}%',
                                  style: const TextStyle(
                                    fontSize: 12,
                                    fontWeight: FontWeight.w600,
                                    color: AppColors.primary,
                                    fontFamily: 'Tajawal',
                                  ),
                                ),
                              ),
                              TextButton(
                                onPressed:
                                    () => downloadProvider.cancelLectureDownload(
                                      lecture.id,
                                    ),
                                style: TextButton.styleFrom(
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 8,
                                    vertical: 4,
                                  ),
                                  minimumSize: Size.zero,
                                  tapTargetSize:
                                      MaterialTapTargetSize.shrinkWrap,
                                ),
                                child: Text(
                                  isAr ? 'ط¥ظ„ط؛ط§ط،' : 'Cancel',
                                  style: const TextStyle(
                                    color: Colors.redAccent,
                                    fontSize: 11.5,
                                    fontWeight: FontWeight.bold,
                                  ),
                                ),
                              ),
                            ],
                          ),
                        );
                      }

                      if (isDownloaded) {
                        return InkWell(
                          onTap:
                              () => widget.onShowDownloadedLectureSheet(
                                context,
                                lecture,
                                downloadProvider,
                                isAr,
                                isDark,
                              ),
                          borderRadius: BorderRadius.circular(10),
                          child: Container(
                            padding: const EdgeInsets.symmetric(
                              horizontal: 12,
                              vertical: 8,
                            ),
                            decoration: BoxDecoration(
                              color: const Color(
                                0xFF059669,
                              ).withValues(alpha: 0.08),
                              borderRadius: BorderRadius.circular(10),
                              border: Border.all(
                                color: const Color(
                                  0xFF059669,
                                ).withValues(alpha: 0.25),
                              ),
                            ),
                            child: Row(
                              children: [
                                const Icon(
                                  Icons.check_circle_rounded,
                                  color: Color(0xFF059669),
                                  size: 18,
                                ),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: Text(
                                    isAr
                                        ? 'طھظ… طھظ†ط²ظٹظ„ ط§ظ„ظ…ط­ط§ط¶ط±ط© (ظ…طھط§ط­ط© ط£ظˆظپظ„ط§ظٹظ† ط¨ط¯ظˆظ† ط¥ظ†طھط±ظ†طھ)'
                                        : 'Downloaded (Available Offline)',
                                    style: const TextStyle(
                                      fontSize: 12,
                                      fontWeight: FontWeight.w600,
                                      color: Color(0xFF059669),
                                      fontFamily: 'Tajawal',
                                    ),
                                  ),
                                ),
                                const Icon(
                                  Icons.keyboard_arrow_down_rounded,
                                  color: Color(0xFF059669),
                                  size: 18,
                                ),
                              ],
                            ),
                          ),
                        );
                      }

                      return InkWell(
                        onTap: () async {
                          AppSnackbar.show(
                            context,
                            isAr
                                ? 'ط¬ط§ط±ظٹ ط¨ط¯ط، طھظ†ط²ظٹظ„ ط§ظ„ظ…ط­ط§ط¶ط±ط©...'
                                : 'Starting download...',
                          );
                          final success =
                              await downloadProvider.downloadLecture(
                                lecture: lecture,
                                courseId: course.id,
                                courseTitle: course.title,
                              );
                          if (context.mounted && success) {
                            AppSnackbar.showSuccess(
                              context,
                              isAr
                                  ? 'طھظ… ط§ظƒطھظ…ط§ظ„ طھظ†ط²ظٹظ„ ط§ظ„ظ…ط­ط§ط¶ط±ط© ط¨ظ†ط¬ط§ط­!'
                                  : 'Lesson downloaded successfully!',
                            );
                          }
                        },
                        borderRadius: BorderRadius.circular(10),
                        child: Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 12,
                            vertical: 8,
                          ),
                          decoration: BoxDecoration(
                            color:
                                isDark
                                    ? AppColors.darkSurfaceMuted
                                    : const Color(0xFFF8FAFC),
                            borderRadius: BorderRadius.circular(10),
                            border: Border.all(color: borderColor),
                          ),
                          child: Row(
                            children: [
                              const Icon(
                                Icons.download_for_offline_outlined,
                                color: AppColors.primary,
                                size: 18,
                              ),
                              const SizedBox(width: 8),
                              Expanded(
                                child: Text(
                                  isAr
                                      ? 'طھط­ظ…ظٹظ„ ط§ظ„ظ…ط­ط§ط¶ط±ط© ظ„ظ„ظ…ط´ط§ظ‡ط¯ط© ط¨ط¯ظˆظ† ط¥ظ†طھط±ظ†طھ'
                                      : 'Download for offline viewing',
                                  style: TextStyle(
                                    fontSize: 12,
                                    fontWeight: FontWeight.w600,
                                    color: textColor,
                                    fontFamily: 'Tajawal',
                                  ),
                                ),
                              ),
                              const Icon(
                                Icons.arrow_forward_ios_rounded,
                                size: 12,
                                color: AppColors.primary,
                              ),
                            ],
                          ),
                        ),
                      );
                    },
                  ),
                ],
              ],
            ),
          ),
          const SizedBox(height: 14),
        ],

        // 2. Article Reader Card (If active lecture is an Article)
        if (lecture != null && lecture.isArticle) ...[
          Container(
            padding: const EdgeInsets.all(16),
            decoration: BoxDecoration(
              color: cardBg,
              borderRadius: BorderRadius.circular(14),
              border: Border.all(
                color: const Color(0xFF10B981).withValues(alpha: 0.3),
              ),
              boxShadow: [
                BoxShadow(
                  color: const Color(
                    0xFF10B981,
                  ).withValues(alpha: isDark ? 0.15 : 0.05),
                  blurRadius: 10,
                  offset: const Offset(0, 3),
                ),
              ],
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Icon(
                      Icons.menu_book_rounded,
                      color: Color(0xFF10B981),
                      size: 20,
                    ),
                    const SizedBox(width: 8),
                    Text(
                      context.loc.playerFullArticleContent,
                      style: const TextStyle(
                        fontSize: 14,
                        fontWeight: FontWeight.bold,
                        color: Color(0xFF10B981),
                        fontFamily: 'Tajawal',
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 12),
                Divider(color: borderColor),
                const SizedBox(height: 10),
                Text(
                  (lecture.articleContent != null &&
                          lecture.articleContent!.trim().isNotEmpty)
                      ? lecture.articleContent!
                      : context.loc.playerArticlePlaceholder,
                  style: TextStyle(
                    fontSize: 13,
                    color: textColor,
                    height: 1.65,
                    fontFamily: 'Tajawal',
                  ),
                ),
              ],
            ),
          ),
          const SizedBox(height: 14),
        ],

        // 3. Course Description / Overview Card
        if (hasDescription) ...[
          Container(
            padding: const EdgeInsets.all(16),
            decoration: BoxDecoration(
              color: cardBg,
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: borderColor),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Icon(
                      Icons.info_outline_rounded,
                      color: AppColors.primary,
                      size: 18,
                    ),
                    const SizedBox(width: 8),
                    Text(
                      context.loc.playerAboutCourseTitle,
                      style: TextStyle(
                        fontSize: 14,
                        fontWeight: FontWeight.bold,
                        color: textColor,
                        fontFamily: 'Tajawal',
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 10),
                Text(
                  descriptionText,
                  maxLines: _isDescriptionExpanded ? null : 3,
                  overflow: _isDescriptionExpanded
                      ? TextOverflow.visible
                      : TextOverflow.ellipsis,
                  style: TextStyle(
                    fontSize: 12.5,
                    color: textSubColor,
                    height: 1.55,
                    fontFamily: 'Tajawal',
                  ),
                ),
                if (descriptionText.length > 220) ...[
                  const SizedBox(height: 8),
                  InkWell(
                    onTap: () => setState(
                      () => _isDescriptionExpanded = !_isDescriptionExpanded,
                    ),
                    borderRadius: BorderRadius.circular(6),
                    child: Padding(
                      padding: const EdgeInsets.symmetric(vertical: 4),
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Text(
                            _isDescriptionExpanded
                                ? context.loc.playerShowLess
                                : context.loc.playerReadMore,
                            style: const TextStyle(
                              fontSize: 12,
                              fontWeight: FontWeight.bold,
                              color: AppColors.primary,
                              fontFamily: 'Tajawal',
                            ),
                          ),
                          Icon(
                            _isDescriptionExpanded
                                ? Icons.keyboard_arrow_up_rounded
                                : Icons.keyboard_arrow_down_rounded,
                            size: 18,
                            color: AppColors.primary,
                          ),
                        ],
                      ),
                    ),
                  ),
                ],
              ],
            ),
          ),
          const SizedBox(height: 14),
        ],

        // 4. What You Will Learn Card
        if (course.learnings.isNotEmpty) ...[
          Container(
            padding: const EdgeInsets.all(16),
            decoration: BoxDecoration(
              color: cardBg,
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: borderColor),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Icon(
                      Icons.check_circle_outline_rounded,
                      color: Color(0xFF10B981),
                      size: 18,
                    ),
                    const SizedBox(width: 8),
                    Text(
                      context.loc.playerWhatYouWillLearn,
                      style: TextStyle(
                        fontSize: 14,
                        fontWeight: FontWeight.bold,
                        color: textColor,
                        fontFamily: 'Tajawal',
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 12),
                ...course.learnings.map((item) {
                  return Padding(
                    padding: const EdgeInsets.only(bottom: 8),
                    child: Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        const Icon(
                          Icons.check_circle_rounded,
                          color: Color(0xFF10B981),
                          size: 16,
                        ),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            item,
                            style: TextStyle(
                              fontSize: 12.5,
                              color: textColor,
                              height: 1.4,
                              fontFamily: 'Tajawal',
                            ),
                          ),
                        ),
                      ],
                    ),
                  );
                }),
              ],
            ),
          ),
          const SizedBox(height: 14),
        ],

        // 5. Course Details Highlights (4-Grid)
        Container(
          padding: const EdgeInsets.all(14),
          decoration: BoxDecoration(
            color: cardBg,
            borderRadius: BorderRadius.circular(14),
            border: Border.all(color: borderColor),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                context.loc.playerCourseInfoTitle,
                style: TextStyle(
                  fontSize: 13.5,
                  fontWeight: FontWeight.bold,
                  color: textColor,
                  fontFamily: 'Tajawal',
                ),
              ),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: _buildInfoFeatureTile(
                      icon: Icons.schedule_rounded,
                      title: context.loc.playerTotalDurationTitle,
                      value: course.getFormattedDuration(context),
                      textColor: textColor,
                      textSubColor: textSubColor,
                      isDark: isDark,
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: _buildInfoFeatureTile(
                      icon: Icons.play_lesson_rounded,
                      title: context.loc.playerTotalLessonsTitle,
                      value: context.loc.playerLessonsNumber(
                        course.calculatedTotalLectures.toString(),
                      ),
                      textColor: textColor,
                      textSubColor: textSubColor,
                      isDark: isDark,
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 10),
              Row(
                children: [
                  Expanded(
                    child: _buildInfoFeatureTile(
                      icon: Icons.bar_chart_rounded,
                      title: context.loc.playerLevelTitle,
                      value: course.level.isNotEmpty
                          ? course.level
                          : context.loc.playerAllLevels,
                      textColor: textColor,
                      textSubColor: textSubColor,
                      isDark: isDark,
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: _buildInfoFeatureTile(
                      icon: Icons.language_rounded,
                      title: context.loc.playerLanguageTitle,
                      value: course.language.isNotEmpty
                          ? course.language
                          : context.loc.playerLanguageArabic,
                      textColor: textColor,
                      textSubColor: textSubColor,
                      isDark: isDark,
                    ),
                  ),
                ],
              ),
            ],
          ),
        ),

        const SizedBox(height: 14),

        // 6. Requirements Card (if any)
        if (course.requirements.isNotEmpty) ...[
          Container(
            padding: const EdgeInsets.all(16),
            decoration: BoxDecoration(
              color: cardBg,
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: borderColor),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Icon(
                      Icons.rule_rounded,
                      color: Color(0xFFF59E0B),
                      size: 18,
                    ),
                    const SizedBox(width: 8),
                    Text(
                      context.loc.playerPrerequisitesTitle,
                      style: TextStyle(
                        fontSize: 14,
                        fontWeight: FontWeight.bold,
                        color: textColor,
                        fontFamily: 'Tajawal',
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 12),
                ...course.requirements.map((req) {
                  return Padding(
                    padding: const EdgeInsets.only(bottom: 6),
                    child: Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Container(
                          margin: const EdgeInsets.only(top: 6),
                          width: 5,
                          height: 5,
                          decoration: const BoxDecoration(
                            color: Color(0xFFF59E0B),
                            shape: BoxShape.circle,
                          ),
                        ),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            req,
                            style: TextStyle(
                              fontSize: 12.5,
                              color: textSubColor,
                              height: 1.4,
                              fontFamily: 'Tajawal',
                            ),
                          ),
                        ),
                      ],
                    ),
                  );
                }),
              ],
            ),
          ),
          const SizedBox(height: 14),
        ],

        // 7. Verified Certificate Progress Card
        Container(
          padding: const EdgeInsets.all(16),
          decoration: BoxDecoration(
            color: cardBg,
            borderRadius: BorderRadius.circular(14),
            border: Border.all(
              color: provider.progressPercentage >= 100
                  ? const Color(0xFF10B981)
                  : borderColor,
              width: provider.progressPercentage >= 100 ? 1.5 : 1.0,
            ),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  Container(
                    width: 44,
                    height: 44,
                    decoration: BoxDecoration(
                      color: provider.progressPercentage >= 100
                          ? const Color(0xFFECFDF5)
                          : const Color(0xFFEFF4FF),
                      shape: BoxShape.circle,
                    ),
                    child: Icon(
                      Icons.workspace_premium_rounded,
                      color: provider.progressPercentage >= 100
                          ? const Color(0xFF10B981)
                          : AppColors.primary,
                      size: 24,
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          context.loc.playerCertificateCardTitle,
                          style: TextStyle(
                            fontSize: 13.5,
                            fontWeight: FontWeight.bold,
                            fontFamily: 'Tajawal',
                            color: textColor,
                          ),
                        ),
                        Text(
                          provider.progressPercentage >= 100
                              ? context.loc.playerCourseCompletedSuccess
                              : '${context.loc.playerProgressLabel}: ${provider.completedLecturesCount}/${provider.totalLecturesCount} ${context.loc.playerLessonsCount(provider.totalLecturesCount.toString())} (${provider.progressPercentage}%)',
                          style: TextStyle(
                            fontSize: 11,
                            color: textSubColor,
                            fontFamily: 'Tajawal',
                          ),
                        ),
                      ],
                    ),
                  ),
                  if (provider.certificate != null ||
                      provider.progressPercentage >= 100)
                    AppButton(
                      text: context.loc.playerViewCertificateBtn,
                      width: null,
                      backgroundColor: const Color(0xFF10B981),
                      height: 32,
                      fontSize: 11,
                      borderRadius: 8,
                      padding: const EdgeInsets.symmetric(horizontal: 12),
                      onPressed: () {
                        if (provider.certificate != null) {
                          Navigator.push(
                            context,
                            MaterialPageRoute(
                              builder: (_) => CertificateViewScreen(
                                initialCertificate: provider.certificate,
                              ),
                            ),
                          );
                        } else {
                          Navigator.pushNamed(context, '/certificates');
                        }
                      },
                    ),
                ],
              ),
              const SizedBox(height: 12),
              ClipRRect(
                borderRadius: BorderRadius.circular(4),
                child: LinearProgressIndicator(
                  value: (provider.progressPercentage / 100).clamp(0.0, 1.0),
                  minHeight: 6,
                  backgroundColor: isDark
                      ? AppColors.darkBackground
                      : const Color(0xFFE2E8F0),
                  valueColor: AlwaysStoppedAnimation<Color>(
                    provider.progressPercentage >= 100
                        ? const Color(0xFF10B981)
                        : AppColors.primary,
                  ),
                ),
              ),
            ],
          ),
        ),

        const SizedBox(height: 14),

        // 8. Instructor Box
        Container(
          padding: const EdgeInsets.all(16),
          decoration: BoxDecoration(
            color: cardBg,
            borderRadius: BorderRadius.circular(14),
            border: Border.all(color: borderColor),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  AppNetworkImage(
                    url: course.instructorAvatarUrl,
                    width: 48,
                    height: 48,
                    shape: BoxShape.circle,
                    errorWidget: Container(
                      width: 48,
                      height: 48,
                      decoration: const BoxDecoration(
                        color: AppColors.primaryDark,
                        shape: BoxShape.circle,
                      ),
                      child: const Icon(
                        Icons.person_rounded,
                        color: Colors.white,
                        size: 26,
                      ),
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          course.instructorName,
                          style: TextStyle(
                            fontSize: 14,
                            fontWeight: FontWeight.bold,
                            fontFamily: 'Tajawal',
                            color: textColor,
                          ),
                        ),
                        Text(
                          course.instructorTitle ??
                              context.loc.playerCertifiedInstructor,
                          style: TextStyle(
                            fontSize: 11,
                            color: textSubColor,
                            fontFamily: 'Tajawal',
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
              if (course.instructorAbout != null &&
                  course.instructorAbout!.trim().isNotEmpty) ...[
                const SizedBox(height: 10),
                Text(
                  course.instructorAbout!.trim(),
                  style: TextStyle(
                    fontSize: 12,
                    color: textSubColor,
                    height: 1.45,
                    fontFamily: 'Tajawal',
                  ),
                ),
              ],
            ],
          ),
        ),
      ],
    );
  }

  Widget _buildInfoFeatureTile({
    required IconData icon,
    required String title,
    required String value,
    required Color textColor,
    required Color textSubColor,
    required bool isDark,
  }) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
      decoration: BoxDecoration(
        color: isDark ? AppColors.darkBackground : const Color(0xFFF8FAFC),
        borderRadius: BorderRadius.circular(10),
      ),
      child: Row(
        children: [
          Icon(icon, size: 18, color: AppColors.primary),
          const SizedBox(width: 8),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  title,
                  style: TextStyle(
                    fontSize: 10,
                    color: textSubColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
                Text(
                  value,
                  style: TextStyle(
                    fontSize: 11.5,
                    fontWeight: FontWeight.bold,
                    color: textColor,
                    fontFamily: 'Tajawal',
                  ),
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
