import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:mobile/core/extensions/localization_ext.dart';
import 'package:mobile/core/theme/app_colors.dart';
import 'package:mobile/core/utils/app_snackbar.dart';
import 'package:mobile/core/widgets/app_button.dart';
import 'package:mobile/core/widgets/app_network_image.dart';
import 'package:mobile/features/courses/data/models/course_details_model.dart';
import 'package:mobile/features/courses/data/models/course_rating_model.dart';
import 'package:mobile/features/learning/presentation/providers/course_learning_provider.dart';

class LessonPlayerRatingsTab extends StatefulWidget {
  final CourseLearningProvider provider;
  final CourseDetailsModel course;
  final Color cardBg;
  final Color borderColor;
  final Color textColor;
  final Color textSubColor;
  final bool isDark;
  final bool isAr;

  const LessonPlayerRatingsTab({
    super.key,
    required this.provider,
    required this.course,
    required this.cardBg,
    required this.borderColor,
    required this.textColor,
    required this.textSubColor,
    required this.isDark,
    required this.isAr,
  });

  @override
  State<LessonPlayerRatingsTab> createState() => _LessonPlayerRatingsTabState();
}

class _LessonPlayerRatingsTabState extends State<LessonPlayerRatingsTab> {
  final TextEditingController _ratingReviewController = TextEditingController();
  int _userRatingValue = 5;
  bool _isEditingExistingRating = false;

  @override
  void dispose() {
    _ratingReviewController.dispose();
    super.dispose();
  }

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
    final allRatings = provider.courseRatings;
    final summary =
        (provider.ratingSummary != null &&
            (provider.ratingSummary!.fiveStarCount +
                    provider.ratingSummary!.fourStarCount +
                    provider.ratingSummary!.threeStarCount +
                    provider.ratingSummary!.twoStarCount +
                    provider.ratingSummary!.oneStarCount >
                0))
        ? provider.ratingSummary!
        : CourseRatingSummaryModel.fromRatingsList(
            allRatings,
            fallbackAvg: course.averageRating > 0
                ? course.averageRating
                : provider.ratingSummary?.averageRating,
            fallbackTotal: course.totalRatings > 0
                ? course.totalRatings
                : provider.ratingSummary?.totalRatings,
          );
    final myRating = provider.myRating;
    final progress = provider.progressPercentage;
    final canRate = provider.canRate || progress >= 80;

    return ListView(
      physics: const BouncingScrollPhysics(),
      padding: const EdgeInsets.all(16),
      children: [
        // 1. Rating Summary Header Card (Udemy & EduLab MVC style)
        Container(
          padding: const EdgeInsets.all(16),
          decoration: BoxDecoration(
            color: cardBg,
            borderRadius: BorderRadius.circular(16),
            border: Border.all(color: borderColor),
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
              Text(
                context.loc.playerCourseFeedbackTitle,
                style: TextStyle(
                  fontSize: 14,
                  fontWeight: FontWeight.bold,
                  fontFamily: 'Tajawal',
                  color: textColor,
                ),
              ),
              const SizedBox(height: 14),
              Row(
                crossAxisAlignment: CrossAxisAlignment.center,
                children: [
                  // Big rating circle / score
                  Container(
                    width: 82,
                    height: 82,
                    decoration: BoxDecoration(
                      gradient: const LinearGradient(
                        colors: [Color(0xFFF59E0B), Color(0xFFD97706)],
                        begin: Alignment.topLeft,
                        end: Alignment.bottomRight,
                      ),
                      borderRadius: BorderRadius.circular(16),
                      boxShadow: [
                        BoxShadow(
                          color: const Color(
                            0xFFF59E0B,
                          ).withValues(alpha: 0.35),
                          blurRadius: 10,
                          offset: const Offset(0, 4),
                        ),
                      ],
                    ),
                    child: Column(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        Text(
                          summary.averageRating.toStringAsFixed(1),
                          style: const TextStyle(
                            fontSize: 26,
                            fontWeight: FontWeight.w900,
                            color: Colors.white,
                            fontFamily: 'Inter',
                          ),
                        ),
                        Text(
                          context.loc.playerOutOf5,
                          style: const TextStyle(
                            fontSize: 9.5,
                            fontWeight: FontWeight.bold,
                            color: Colors.white70,
                            fontFamily: 'Tajawal',
                          ),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(width: 14),
                  // Rating Breakdown Bars (5âک… to 1âک…)
                  Expanded(
                    child: Column(
                      children: [
                        _buildRatingBarRow(
                          5,
                          summary.fiveStarRatio,
                          summary.fiveStarCount,
                          textColor,
                          textSubColor,
                          isDark,
                        ),
                        const SizedBox(height: 4),
                        _buildRatingBarRow(
                          4,
                          summary.fourStarRatio,
                          summary.fourStarCount,
                          textColor,
                          textSubColor,
                          isDark,
                        ),
                        const SizedBox(height: 4),
                        _buildRatingBarRow(
                          3,
                          summary.threeStarRatio,
                          summary.threeStarCount,
                          textColor,
                          textSubColor,
                          isDark,
                        ),
                        const SizedBox(height: 4),
                        _buildRatingBarRow(
                          2,
                          summary.twoStarRatio,
                          summary.twoStarCount,
                          textColor,
                          textSubColor,
                          isDark,
                        ),
                        const SizedBox(height: 4),
                        _buildRatingBarRow(
                          1,
                          summary.oneStarRatio,
                          summary.oneStarCount,
                          textColor,
                          textSubColor,
                          isDark,
                        ),
                      ],
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              Center(
                child: Text(
                  context.loc.playerRatingsFromEnrolledCount(
                    summary.totalRatings.toString(),
                  ),
                  style: TextStyle(
                    fontSize: 11,
                    color: textSubColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
              ),
            ],
          ),
        ),

        const SizedBox(height: 16),

        // 2. Student Rating Box (Incentive / Existing Rating / New Rating Form)
        // Case A: User has not reached 80% and hasn't rated yet
        if (!canRate && myRating == null) ...[
          Container(
            padding: const EdgeInsets.all(16),
            decoration: BoxDecoration(
              color: const Color(0xFFEFF6FF),
              borderRadius: BorderRadius.circular(16),
              border: Border.all(color: const Color(0xFFBFDBFE)),
            ),
            child: Column(
              children: [
                Container(
                  width: 44,
                  height: 44,
                  decoration: const BoxDecoration(
                    color: Color(0xFFDBEAFE),
                    shape: BoxShape.circle,
                  ),
                  child: const Icon(
                    Icons.emoji_events_rounded,
                    color: Color(0xFF2563EB),
                    size: 24,
                  ),
                ),
                const SizedBox(height: 10),
                Text(
                  context.loc.playerKeepLearningToRate,
                  style: const TextStyle(
                    fontSize: 14,
                    fontWeight: FontWeight.bold,
                    color: Color(0xFF1E3A8A),
                    fontFamily: 'Tajawal',
                  ),
                ),
                const SizedBox(height: 4),
                Text(
                  context.loc.playerRateAfter80Hint,
                  textAlign: TextAlign.center,
                  style: const TextStyle(
                    fontSize: 11.5,
                    color: Color(0xFF3B82F6),
                    fontFamily: 'Tajawal',
                  ),
                ),
                const SizedBox(height: 12),
                Row(
                  mainAxisAlignment: MainAxisAlignment.spaceBetween,
                  children: [
                    Text(
                      context.loc.playerCurrentProgressLabel,
                      style: const TextStyle(
                        fontSize: 11,
                        fontWeight: FontWeight.bold,
                        color: Color(0xFF1E40AF),
                        fontFamily: 'Tajawal',
                      ),
                    ),
                    Text(
                      '$progress%',
                      style: const TextStyle(
                        fontSize: 11.5,
                        fontWeight: FontWeight.bold,
                        color: Color(0xFF1E40AF),
                        fontFamily: 'Inter',
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 6),
                ClipRRect(
                  borderRadius: BorderRadius.circular(6),
                  child: LinearProgressIndicator(
                    value: (progress / 100.0).clamp(0.0, 1.0),
                    minHeight: 6,
                    backgroundColor: const Color(0xFFBFDBFE),
                    valueColor: const AlwaysStoppedAnimation<Color>(
                      Color(0xFF2563EB),
                    ),
                  ),
                ),
              ],
            ),
          ),
          const SizedBox(height: 16),
        ],

        // Case B: User already rated and not currently in edit mode
        if (myRating != null && !_isEditingExistingRating) ...[
          Container(
            padding: const EdgeInsets.all(16),
            decoration: BoxDecoration(
              color: isDark ? const Color(0xFF1E293B) : const Color(0xFFF0FDF4),
              borderRadius: BorderRadius.circular(16),
              border: Border.all(color: const Color(0xFF86EFAC)),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Icon(
                      Icons.stars_rounded,
                      color: Color(0xFF16A34A),
                      size: 22,
                    ),
                    const SizedBox(width: 8),
                    Text(
                      context.loc.playerYourCurrentRating,
                      style: const TextStyle(
                        fontSize: 14,
                        fontWeight: FontWeight.bold,
                        color: Color(0xFF16A34A),
                        fontFamily: 'Tajawal',
                      ),
                    ),
                    const Spacer(),
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 8,
                        vertical: 3,
                      ),
                      decoration: BoxDecoration(
                        color: const Color(0xFF16A34A).withValues(alpha: 0.15),
                        borderRadius: BorderRadius.circular(8),
                      ),
                      child: Row(
                        children: [
                          const Icon(
                            Icons.star_rounded,
                            color: Color(0xFFF59E0B),
                            size: 14,
                          ),
                          const SizedBox(width: 3),
                          Text(
                            '${myRating.rating.toStringAsFixed(0)} / 5',
                            style: const TextStyle(
                              fontSize: 11,
                              fontWeight: FontWeight.bold,
                              color: Color(0xFF16A34A),
                              fontFamily: 'Inter',
                            ),
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 10),
                Row(
                  children: List.generate(5, (index) {
                    return Icon(
                      index < myRating.rating
                          ? Icons.star_rounded
                          : Icons.star_border_rounded,
                      color: const Color(0xFFF59E0B),
                      size: 20,
                    );
                  }),
                ),
                if (myRating.comment != null &&
                    myRating.comment!.trim().isNotEmpty) ...[
                  const SizedBox(height: 8),
                  Container(
                    width: double.infinity,
                    padding: const EdgeInsets.all(10),
                    decoration: BoxDecoration(
                      color: isDark ? AppColors.darkBackground : Colors.white,
                      borderRadius: BorderRadius.circular(10),
                      border: Border.all(color: borderColor),
                    ),
                    child: Text(
                      myRating.comment!,
                      style: TextStyle(
                        fontSize: 12.5,
                        color: textColor,
                        fontFamily: 'Tajawal',
                        height: 1.4,
                      ),
                    ),
                  ),
                ],
                const SizedBox(height: 12),
                Row(
                  children: [
                    Expanded(
                      child: OutlinedButton.icon(
                        onPressed: () {
                          setState(() {
                            _userRatingValue = myRating.rating.round().clamp(
                              1,
                              5,
                            );
                            _ratingReviewController.text =
                                myRating.comment ?? '';
                            _isEditingExistingRating = true;
                          });
                        },
                        icon: const Icon(Icons.edit_outlined, size: 16),
                        label: Text(
                          context.loc.playerEditRating,
                          style: const TextStyle(
                            fontSize: 12,
                            fontWeight: FontWeight.bold,
                            fontFamily: 'Tajawal',
                          ),
                        ),
                        style: OutlinedButton.styleFrom(
                          foregroundColor: AppColors.primary,
                          side: const BorderSide(color: AppColors.primary),
                          shape: RoundedRectangleBorder(
                            borderRadius: BorderRadius.circular(10),
                          ),
                          padding: const EdgeInsets.symmetric(vertical: 8),
                        ),
                      ),
                    ),
                    const SizedBox(width: 8),
                    IconButton(
                      tooltip: context.loc.playerDeleteRatingTooltip,
                      icon: const Icon(
                        Icons.delete_outline_rounded,
                        color: Color(0xFFEF4444),
                        size: 20,
                      ),
                      onPressed: () => _confirmDeleteRating(provider, isAr),
                    ),
                  ],
                ),
              ],
            ),
          ),
          const SizedBox(height: 16),
        ],

        // Case C: Eligible to rate OR currently editing
        if ((canRate && myRating == null) || _isEditingExistingRating) ...[
          Container(
            padding: const EdgeInsets.all(16),
            decoration: BoxDecoration(
              color: cardBg,
              borderRadius: BorderRadius.circular(16),
              border: Border.all(
                color: AppColors.primary.withValues(alpha: 0.3),
              ),
              boxShadow: [
                BoxShadow(
                  color: AppColors.primary.withValues(alpha: 0.05),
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
                    Icon(
                      _isEditingExistingRating
                          ? Icons.edit_note_rounded
                          : Icons.rate_review_rounded,
                      color: AppColors.primary,
                      size: 20,
                    ),
                    const SizedBox(width: 8),
                    Text(
                      _isEditingExistingRating
                          ? context.loc.playerUpdateRatingTitle
                          : context.loc.playerRateCourseTitle,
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
                Center(
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: List.generate(5, (index) {
                      final starValue = index + 1;
                      final isSelected = starValue <= _userRatingValue;
                      return GestureDetector(
                        onTap: () {
                          HapticFeedback.selectionClick();
                          setState(() => _userRatingValue = starValue);
                        },
                        child: Padding(
                          padding: const EdgeInsets.symmetric(horizontal: 4),
                          child: Icon(
                            isSelected
                                ? Icons.star_rounded
                                : Icons.star_border_rounded,
                            size: 34,
                            color: const Color(0xFFF59E0B),
                          ),
                        ),
                      );
                    }),
                  ),
                ),
                const SizedBox(height: 6),
                Center(
                  child: Text(
                    _getRatingLabelText(_userRatingValue, isAr),
                    style: const TextStyle(
                      fontSize: 12,
                      fontWeight: FontWeight.bold,
                      color: Color(0xFFF59E0B),
                      fontFamily: 'Tajawal',
                    ),
                  ),
                ),
                const SizedBox(height: 12),
                Container(
                  decoration: BoxDecoration(
                    color: isDark
                        ? AppColors.darkBackground
                        : const Color(0xFFF8FAFC),
                    borderRadius: BorderRadius.circular(12),
                    border: Border.all(color: borderColor),
                  ),
                  padding: const EdgeInsets.symmetric(
                    horizontal: 12,
                    vertical: 4,
                  ),
                  child: TextField(
                    controller: _ratingReviewController,
                    maxLines: 3,
                    style: TextStyle(
                      fontSize: 12.5,
                      color: textColor,
                      fontFamily: 'Tajawal',
                    ),
                    decoration: InputDecoration(
                      hintText: context.loc.playerWriteReviewHint,
                      hintStyle: TextStyle(
                        fontSize: 11.5,
                        color: textSubColor,
                        fontFamily: 'Tajawal',
                      ),
                      border: InputBorder.none,
                    ),
                  ),
                ),
                const SizedBox(height: 14),
                Row(
                  children: [
                    Expanded(
                      child: AppButton(
                        text: _isEditingExistingRating
                            ? context.loc.playerSaveChangesBtn
                            : context.loc.playerSubmitReviewBtn,
                        isLoading: provider.isSubmittingRating,
                        height: 40,
                        fontSize: 12.5,
                        borderRadius: 10,
                        onPressed: () async {
                          final loc = context.loc;
                          final success = await provider.submitRating(
                            _userRatingValue,
                            _ratingReviewController.text.trim(),
                          );
                          if (!mounted || !context.mounted) return;
                          if (success) {
                            setState(() => _isEditingExistingRating = false);
                            AppSnackbar.showSuccess(
                              context,
                              loc.playerRatingSubmitSuccess,
                            );
                          } else {
                            AppSnackbar.showError(
                              context,
                              loc.playerRatingSubmitFailed,
                            );
                          }
                        },
                      ),
                    ),
                    if (_isEditingExistingRating) ...[
                      const SizedBox(width: 8),
                      TextButton(
                        onPressed: () =>
                            setState(() => _isEditingExistingRating = false),
                        child: Text(
                          context.loc.playerCancelReply,
                          style: TextStyle(
                            fontSize: 12,
                            color: textSubColor,
                            fontFamily: 'Tajawal',
                          ),
                        ),
                      ),
                    ],
                  ],
                ),
              ],
            ),
          ),
          const SizedBox(height: 16),
        ],

        // 3. Student Reviews List Section
        Row(
          mainAxisAlignment: MainAxisAlignment.spaceBetween,
          children: [
            Text(
              context.loc.playerLearnerReviewsTitle,
              style: TextStyle(
                fontSize: 13.5,
                fontWeight: FontWeight.bold,
                fontFamily: 'Tajawal',
                color: textColor,
              ),
            ),
            if (allRatings.isNotEmpty)
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
                decoration: BoxDecoration(
                  color: isDark
                      ? AppColors.darkBackground
                      : const Color(0xFFF1F5F9),
                  borderRadius: BorderRadius.circular(8),
                ),
                child: Text(
                  context.loc.playerReviewsCount(allRatings.length.toString()),
                  style: TextStyle(
                    fontSize: 11,
                    fontWeight: FontWeight.bold,
                    color: textSubColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
              ),
          ],
        ),
        const SizedBox(height: 10),

        if (provider.isLoadingRatings && allRatings.isEmpty)
          const Padding(
            padding: EdgeInsets.symmetric(vertical: 30),
            child: Center(
              child: CircularProgressIndicator(color: AppColors.primary),
            ),
          )
        else if (allRatings.isEmpty)
          Container(
            padding: const EdgeInsets.all(24),
            decoration: BoxDecoration(
              color: cardBg,
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: borderColor),
            ),
            child: Column(
              mainAxisAlignment: MainAxisAlignment.center,
              children: [
                Icon(
                  Icons.star_outline_rounded,
                  size: 40,
                  color: textSubColor.withValues(alpha: 0.4),
                ),
                const SizedBox(height: 8),
                Text(
                  context.loc.playerNoWrittenReviewsTitle,
                  style: TextStyle(
                    fontSize: 13,
                    fontWeight: FontWeight.bold,
                    color: textColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
                const SizedBox(height: 4),
                Text(
                  context.loc.playerNoWrittenReviewsSubtitle,
                  style: TextStyle(
                    fontSize: 11,
                    color: textSubColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
              ],
            ),
          )
        else
          Column(
            children: allRatings.map((rating) {
              return Container(
                margin: const EdgeInsets.only(bottom: 10),
                padding: const EdgeInsets.all(14),
                decoration: BoxDecoration(
                  color: cardBg,
                  borderRadius: BorderRadius.circular(14),
                  border: Border.all(color: borderColor),
                  boxShadow: [
                    BoxShadow(
                      color: Colors.black.withValues(
                        alpha: isDark ? 0.15 : 0.02,
                      ),
                      blurRadius: 6,
                      offset: const Offset(0, 2),
                    ),
                  ],
                ),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        AppNetworkImage(
                          url: rating.avatarUrl,
                          width: 32,
                          height: 32,
                          shape: BoxShape.circle,
                          errorWidget: Container(
                            width: 32,
                            height: 32,
                            decoration: BoxDecoration(
                              color: isDark
                                  ? AppColors.darkSurfaceMuted
                                  : AppColors.primary.withValues(alpha: 0.12),
                              shape: BoxShape.circle,
                            ),
                            child: Center(
                              child: Text(
                                rating.userName.isNotEmpty
                                    ? rating.userName[0].toUpperCase()
                                    : 'U',
                                style: const TextStyle(
                                  fontSize: 12,
                                  fontWeight: FontWeight.bold,
                                  color: AppColors.primary,
                                ),
                              ),
                            ),
                          ),
                        ),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                rating.userName,
                                style: TextStyle(
                                  fontSize: 12.5,
                                  fontWeight: FontWeight.bold,
                                  fontFamily: 'Tajawal',
                                  color: textColor,
                                ),
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                              ),
                              const SizedBox(height: 2),
                              Row(
                                children: [
                                  Row(
                                    children: List.generate(5, (sIdx) {
                                      return Icon(
                                        sIdx < rating.rating
                                            ? Icons.star_rounded
                                            : Icons.star_border_rounded,
                                        size: 13,
                                        color: const Color(0xFFF59E0B),
                                      );
                                    }),
                                  ),
                                  const SizedBox(width: 6),
                                  Text(
                                    rating.formattedDate,
                                    style: TextStyle(
                                      fontSize: 10,
                                      color: textSubColor,
                                      fontFamily: 'Inter',
                                    ),
                                  ),
                                ],
                              ),
                            ],
                          ),
                        ),
                      ],
                    ),
                    if (rating.comment != null &&
                        rating.comment!.trim().isNotEmpty) ...[
                      const SizedBox(height: 10),
                      Text(
                        rating.comment!,
                        style: TextStyle(
                          fontSize: 12.5,
                          color: textColor,
                          fontFamily: 'Tajawal',
                          height: 1.4,
                        ),
                      ),
                    ],
                  ],
                ),
              );
            }).toList(),
          ),
      ],
    );
  }

  Widget _buildRatingBarRow(
    int stars,
    double ratio,
    int count,
    Color textColor,
    Color textSubColor,
    bool isDark,
  ) {
    final percentage = (ratio * 100).round();
    return Row(
      children: [
        SizedBox(
          width: 12,
          child: Text(
            '$stars',
            style: TextStyle(
              fontSize: 11,
              fontWeight: FontWeight.bold,
              color: textColor,
              fontFamily: 'Inter',
            ),
          ),
        ),
        const SizedBox(width: 2),
        const Icon(Icons.star_rounded, size: 13, color: Color(0xFFF59E0B)),
        const SizedBox(width: 6),
        Expanded(
          child: ClipRRect(
            borderRadius: BorderRadius.circular(4),
            child: LinearProgressIndicator(
              value: ratio.clamp(0.0, 1.0),
              minHeight: 6,
              backgroundColor: isDark
                  ? const Color(0xFF334155)
                  : const Color(0xFFE2E8F0),
              valueColor: const AlwaysStoppedAnimation<Color>(
                Color(0xFFF59E0B),
              ),
            ),
          ),
        ),
        const SizedBox(width: 8),
        SizedBox(
          width: 34,
          child: Text(
            '$percentage%',
            textAlign: TextAlign.end,
            style: TextStyle(
              fontSize: 10,
              fontWeight: FontWeight.bold,
              color: percentage > 0 ? textColor : textSubColor,
              fontFamily: 'Inter',
            ),
          ),
        ),
      ],
    );
  }

  String _getRatingLabelText(int stars, bool isAr) {
    switch (stars) {
      case 5:
        return context.loc.playerRatingLabel5;
      case 4:
        return context.loc.playerRatingLabel4;
      case 3:
        return context.loc.playerRatingLabel3;
      case 2:
        return context.loc.playerRatingLabel2;
      case 1:
      default:
        return context.loc.playerRatingLabel1;
    }
  }

  void _confirmDeleteRating(CourseLearningProvider provider, bool isAr) {
    showDialog(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(
          context.loc.playerDeleteRatingDialogTitle,
          style: const TextStyle(
            fontFamily: 'Tajawal',
            fontWeight: FontWeight.bold,
          ),
        ),
        content: Text(
          context.loc.playerDeleteRatingDialogMessage,
          style: const TextStyle(fontFamily: 'Tajawal'),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx),
            child: Text(
              context.loc.playerCancelReply,
              style: const TextStyle(fontFamily: 'Tajawal'),
            ),
          ),
          AppButton(
            text: context.loc.playerDeleteConfirmBtn,
            width: null,
            backgroundColor: const Color(0xFFEF4444),
            height: 36,
            fontSize: 12,
            borderRadius: 8,
            onPressed: () async {
              Navigator.pop(ctx);
              final success = await provider.deleteRating();
              if (mounted && success) {
                AppSnackbar.showSuccess(
                  context,
                  context.loc.playerRatingDeleteSuccess,
                );
              }
            },
          ),
        ],
      ),
    );
  }
}
