import 'dart:async';
import 'dart:io';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:provider/provider.dart';
import 'package:video_player/video_player.dart';
import 'package:mobile/core/constants/api_constants.dart';
import 'package:mobile/core/extensions/localization_ext.dart';
import 'package:mobile/core/services/auth_storage_service.dart';
import 'package:mobile/core/theme/app_colors.dart';
import 'package:mobile/core/utils/app_snackbar.dart';
import 'package:mobile/core/widgets/app_button.dart';
import 'package:mobile/core/widgets/app_network_image.dart';
import 'package:mobile/features/courses/data/models/course_details_model.dart';
import 'package:mobile/features/courses/presentation/screens/certificate_view_screen.dart';
import 'package:mobile/features/courses/presentation/widgets/fullscreen_video_player.dart';
import 'package:mobile/features/courses/presentation/widgets/lesson_player_chrome.dart';
import 'package:mobile/features/courses/presentation/widgets/lesson_player_overview_tab.dart';
import 'package:mobile/features/courses/presentation/widgets/lesson_player_ratings_tab.dart';
import 'package:mobile/features/learning/data/models/lecture_comment_model.dart';
import 'package:mobile/features/learning/presentation/providers/course_learning_provider.dart';
import 'package:mobile/features/learning/presentation/providers/enrollment_provider.dart';
import 'package:mobile/features/learning/presentation/providers/download_provider.dart';

class LessonPlayerScreen extends StatefulWidget {
  final int? courseId;
  final int? initialLectureId;

  const LessonPlayerScreen({super.key, this.courseId, this.initialLectureId});

  @override
  State<LessonPlayerScreen> createState() => _LessonPlayerScreenState();
}

class _LessonPlayerScreenState extends State<LessonPlayerScreen>
    with TickerProviderStateMixin, WidgetsBindingObserver {
  late TabController _tabController;

  // Real Video Player Controller State
  VideoPlayerController? _videoController;
  int _videoInitGeneration = 0;
  final ValueNotifier<double> _playbackTickNotifier = ValueNotifier<double>(0.0);
  bool _isNativeVideo = false;
  bool _isOfflinePlayback = false;
  bool _isBuffering = false;
  bool _isPlaying = true;
  bool _isMuted = false;
  bool _showControls = true;
  double _playbackSpeed = 1.0;

  // Fallback Simulation State
  double _simulatedSeconds = 0.0;
  double _simulatedTotalSeconds = 300.0;
  Timer? _simulatedTimer;
  Timer? _controlsTimer;

  // Waveform animation
  late AnimationController _waveController;

  // Current Playing Tracking
  int? _currentPlayingLectureId;

  // Comment & Reply & Rating Inputs
  final TextEditingController _commentController = TextEditingController();
  final TextEditingController _replyController = TextEditingController();
  int? _replyingToCommentId;

  bool _isInitialized = false;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _tabController = TabController(length: 4, vsync: this);
    _waveController = AnimationController(
      vsync: this,
      duration: const Duration(milliseconds: 1200),
    )..repeat(reverse: true);
    _resetControlsTimer();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.paused ||
        state == AppLifecycleState.inactive ||
        state == AppLifecycleState.detached) {
      _videoController?.pause();
      if (mounted) setState(() => _isPlaying = false);
    }
  }

  @override
  void deactivate() {
    _videoController?.pause();
    _simulatedTimer?.cancel();
    super.deactivate();
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (!_isInitialized) {
      _isInitialized = true;
      _initCourseData();
    }
  }

  void _initCourseData() {
    int? targetCourseId = widget.courseId;
    int? targetLectureId = widget.initialLectureId;

    // Check Route Arguments
    final routeArgs = ModalRoute.of(context)?.settings.arguments;
    if (routeArgs != null) {
      if (routeArgs is int) {
        targetCourseId = routeArgs;
      } else if (routeArgs is Map) {
        targetCourseId = int.tryParse(routeArgs['courseId']?.toString() ?? '');
        targetLectureId = int.tryParse(
          routeArgs['lectureId']?.toString() ?? '',
        );
      }
    }

    // Fallback: If no courseId, take first enrolled course from EnrollmentProvider
    if (targetCourseId == null || targetCourseId <= 0) {
      final enrollments = context.read<EnrollmentProvider>().courses;
      if (enrollments.isNotEmpty) {
        targetCourseId = enrollments.first.courseId > 0
            ? enrollments.first.courseId
            : enrollments.first.id;
      }
    }

    if (targetCourseId != null && targetCourseId > 0) {
      context.read<CourseLearningProvider>().loadCourse(
        targetCourseId,
        initialLectureId: targetLectureId,
      );
    }
  }

  void _syncWithLecture(CourseLectureModel? lecture) {
    if (lecture == null) return;
    if (_currentPlayingLectureId == lecture.id) return;
    _currentPlayingLectureId = lecture.id;
    _initVideoForLecture(lecture);
  }

  Future<void> _disposeVideoController() async {
    if (_videoController != null) {
      try {
        _videoController!.removeListener(_videoListener);
        await _videoController!.dispose();
      } catch (_) {}
      _videoController = null;
    }
  }

  Future<void> _initVideoForLecture(CourseLectureModel lecture) async {
    final initGen = ++_videoInitGeneration;
    _simulatedTimer?.cancel();
    await _disposeVideoController();
    if (!mounted || initGen != _videoInitGeneration) return;

    if (lecture.isArticle) {
      if (mounted) {
        setState(() {
          _isBuffering = false;
          _isNativeVideo = false;
          _isPlaying = false;
        });
      }
      return;
    }

    if (mounted) {
      setState(() {
        _isBuffering = true;
        _isNativeVideo = false;
        _simulatedSeconds = 0.0;
        _simulatedTotalSeconds = (lecture.duration > 0 ? lecture.duration : 300)
            .toDouble();
        _isPlaying = true;
      });
    }

    final rawUrl = lecture.videoUrl?.trim() ?? '';
    final url = rawUrl.isNotEmpty ? ApiConstants.formatImageUrl(rawUrl) : '';

    bool nativeSuccess = false;

    // 1. Check if video is downloaded locally for offline playback
    if (!mounted) return;
    try {
      final downloadProvider = context.read<DownloadProvider>();
      final localPath = downloadProvider.getLectureLocalPath(lecture.id);
      if (localPath != null && localPath.isNotEmpty) {
        final file = File(localPath);
        if (file.existsSync()) {
          final controller = VideoPlayerController.file(
            file,
            videoPlayerOptions: VideoPlayerOptions(mixWithOthers: true),
          );
          await controller.initialize();
          if (!mounted ||
              initGen != _videoInitGeneration ||
              _currentPlayingLectureId != lecture.id) {
            await controller.dispose();
            return;
          }
          _videoController = controller;
          controller.addListener(_videoListener);
          await controller.setPlaybackSpeed(_playbackSpeed);
          await controller.setVolume(_isMuted ? 0.0 : 1.0);
          await controller.play();
          setState(() {
            _isNativeVideo = true;
            _isOfflinePlayback = true;
            _isBuffering = false;
            _isPlaying = true;
          });
          nativeSuccess = true;
        }
      }
    } catch (e) {
      debugPrint('[LessonPlayer] Failed to load offline video: $e');
      nativeSuccess = false;
    }

    // 2. Stream from network if not downloaded locally
    if (!nativeSuccess &&
        url.isNotEmpty &&
        (url.startsWith('http://') || url.startsWith('https://'))) {
      try {
        final videoHeaders = <String, String>{};
        final videoUri = Uri.tryParse(url);
        final apiUri = Uri.tryParse(ApiConstants.baseUrl);
        if (videoUri != null &&
            apiUri != null &&
            videoUri.host.isNotEmpty &&
            videoUri.host.toLowerCase() == apiUri.host.toLowerCase()) {
          final token = await AuthStorageService.getAccessToken();
          if (token != null && token.isNotEmpty) {
            videoHeaders['Authorization'] = 'Bearer $token';
          }
        }

        final controller = VideoPlayerController.networkUrl(
          Uri.parse(url),
          httpHeaders: videoHeaders,
          videoPlayerOptions: VideoPlayerOptions(mixWithOthers: true),
        );
        await controller.initialize();
        if (!mounted ||
            initGen != _videoInitGeneration ||
            _currentPlayingLectureId != lecture.id) {
          await controller.dispose();
          return;
        }
        _videoController = controller;
        controller.addListener(_videoListener);
        await controller.setPlaybackSpeed(_playbackSpeed);
        await controller.setVolume(_isMuted ? 0.0 : 1.0);
        await controller.play();
        setState(() {
          _isNativeVideo = true;
          _isOfflinePlayback = false;
          _isBuffering = false;
          _isPlaying = true;
        });
        nativeSuccess = true;
      } catch (_) {
        nativeSuccess = false;
      }
    }

    if (!nativeSuccess && mounted && _currentPlayingLectureId == lecture.id) {
      setState(() {
        _isNativeVideo = false;
        _isOfflinePlayback = false;
        _isBuffering = false;
        _isPlaying = true;
      });
      _startSimulatedEngine();
    }

    _resetControlsTimer();
  }

  void _startSimulatedEngine() {
    _simulatedTimer?.cancel();
    _simulatedTimer = Timer.periodic(const Duration(milliseconds: 250), (t) {
      if (!mounted) {
        t.cancel();
        return;
      }
      if (_isPlaying && !_isBuffering) {
        _simulatedSeconds += 0.25 * _playbackSpeed;
        if (_simulatedSeconds >= _simulatedTotalSeconds) {
          setState(() {
            _simulatedSeconds = _simulatedTotalSeconds;
            _isPlaying = false;
          });
          _onVideoCompleted();
        } else {
          _playbackTickNotifier.value = _simulatedSeconds;
        }
      }
    });
  }

  void _videoListener() {
    if (!mounted || _videoController == null) return;
    final isPlaying = _videoController!.value.isPlaying;
    final isBuffering = _videoController!.value.isBuffering;

    if (isPlaying != _isPlaying || isBuffering != _isBuffering) {
      setState(() {
        _isPlaying = isPlaying;
        _isBuffering = isBuffering;
      });
    } else {
      _playbackTickNotifier.value =
          _videoController!.value.position.inMilliseconds.toDouble();
    }

    if (_videoController!.value.isInitialized &&
        _videoController!.value.position >= _videoController!.value.duration &&
        _videoController!.value.duration > Duration.zero) {
      _onVideoCompleted();
    }
  }

  void _onVideoCompleted() {
    final provider = context.read<CourseLearningProvider>();
    final current = provider.currentLecture;
    if (current != null && !provider.isLectureCompleted(current.id)) {
      provider.toggleLectureCompletion(
        current.id,
        courseId: provider.course?.id ?? 0,
      );
    }
  }

  @override
  void dispose() {
    _videoInitGeneration++;
    WidgetsBinding.instance.removeObserver(this);
    _controlsTimer?.cancel();
    _simulatedTimer?.cancel();
    _playbackTickNotifier.dispose();
    _waveController.dispose();
    _tabController.dispose();
    _commentController.dispose();
    _replyController.dispose();
    if (_videoController != null) {
      try {
        _videoController!.pause();
        _videoController!.removeListener(_videoListener);
        _videoController!.dispose();
      } catch (_) {}
      _videoController = null;
    }
    SystemChrome.setPreferredOrientations([DeviceOrientation.portraitUp]);
    SystemChrome.setEnabledSystemUIMode(SystemUiMode.edgeToEdge);
    super.dispose();
  }

  void _openFullScreen(
    BuildContext context,
    CourseDetailsModel course,
    CourseLectureModel lecture,
    bool isAr,
  ) async {
    HapticFeedback.mediumImpact();
    try {
      await SystemChrome.setPreferredOrientations([
        DeviceOrientation.landscapeLeft,
        DeviceOrientation.landscapeRight,
      ]);
      await SystemChrome.setEnabledSystemUIMode(SystemUiMode.immersiveSticky);
    } catch (_) {}

    if (!context.mounted) return;

    await Navigator.of(context).push(
      MaterialPageRoute(
        builder: (fullCtx) => FullScreenVideoPlayer(
          course: course,
          lecture: lecture,
          videoController: _videoController,
          isNativeVideo: _isNativeVideo,
          isBuffering: _isBuffering,
          isPlaying: _isPlaying,
          isMuted: _isMuted,
          playbackSpeed: _playbackSpeed,
          simulatedSeconds: _simulatedSeconds,
          simulatedTotalSeconds: _simulatedTotalSeconds,
          waveController: _waveController,
          isAr: isAr,
          onTogglePlayPause: _togglePlayPause,
          onSeekRelative: _seekRelative,
          onSeekTo: _seekTo,
          onSpeedChanged: (speed) {
            _setPlaybackSpeed(speed);
          },
          onMuteChanged: (muted) {
            _setMuted(muted);
          },
          onExitFullscreen: () => Navigator.of(fullCtx).maybePop(),
        ),
      ),
    );

    // Restore portrait on return
    try {
      await SystemChrome.setPreferredOrientations([
        DeviceOrientation.portraitUp,
      ]);
      await SystemChrome.setEnabledSystemUIMode(SystemUiMode.edgeToEdge);
    } catch (_) {}

    if (mounted) {
      setState(() {});
      _resetControlsTimer();
    }
  }

  void _resetControlsTimer() {
    _controlsTimer?.cancel();
    if (_isPlaying) {
      _controlsTimer = Timer(const Duration(seconds: 4), () {
        if (mounted && _isPlaying) {
          setState(() => _showControls = false);
        }
      });
    }
  }

  String _formatDuration(double seconds) {
    final int mins = (seconds / 60).floor();
    final int secs = (seconds % 60).floor();
    return '${mins.toString().padLeft(2, '0')}:${secs.toString().padLeft(2, '0')}';
  }

  void _togglePlayPause() {
    HapticFeedback.selectionClick();
    if (_isNativeVideo &&
        _videoController != null &&
        _videoController!.value.isInitialized) {
      if (_videoController!.value.isPlaying) {
        _videoController!.pause();
      } else {
        _videoController!.play();
      }
    } else {
      setState(() => _isPlaying = !_isPlaying);
    }
    _resetControlsTimer();
  }

  void _seekRelative(int seconds) {
    HapticFeedback.selectionClick();
    if (_isNativeVideo &&
        _videoController != null &&
        _videoController!.value.isInitialized) {
      final cur = _videoController!.value.position;
      final target = cur + Duration(seconds: seconds);
      _videoController!.seekTo(target < Duration.zero ? Duration.zero : target);
    } else {
      setState(() {
        _simulatedSeconds = (_simulatedSeconds + seconds).clamp(
          0.0,
          _simulatedTotalSeconds,
        );
      });
    }
    _resetControlsTimer();
  }

  void _seekTo(double seconds) {
    if (_isNativeVideo &&
        _videoController != null &&
        _videoController!.value.isInitialized) {
      _videoController!.seekTo(
        Duration(milliseconds: (seconds * 1000).toInt()),
      );
    } else {
      setState(() => _simulatedSeconds = seconds);
    }
    _resetControlsTimer();
  }

  void _setPlaybackSpeed(double nextSpeed) async {
    setState(() => _playbackSpeed = nextSpeed);
    if (_isNativeVideo &&
        _videoController != null &&
        _videoController!.value.isInitialized) {
      await _videoController!.setPlaybackSpeed(nextSpeed);
    }
  }

  void _setMuted(bool muted) async {
    setState(() => _isMuted = muted);
    if (_isNativeVideo &&
        _videoController != null &&
        _videoController!.value.isInitialized) {
      await _videoController!.setVolume(muted ? 0.0 : 1.0);
    }
  }

  void _toggleSpeed() {
    HapticFeedback.selectionClick();
    double nextSpeed;
    if (_playbackSpeed == 1.0) {
      nextSpeed = 1.25;
    } else if (_playbackSpeed == 1.25) {
      nextSpeed = 1.5;
    } else if (_playbackSpeed == 1.5) {
      nextSpeed = 2.0;
    } else if (_playbackSpeed == 2.0) {
      nextSpeed = 0.75;
    } else {
      nextSpeed = 1.0;
    }
    _setPlaybackSpeed(nextSpeed);
    _resetControlsTimer();
  }

  void _toggleMute() {
    HapticFeedback.selectionClick();
    _setMuted(!_isMuted);
    _resetControlsTimer();
  }

  void _selectLecture(CourseLearningProvider provider, int secIdx, int lesIdx) {
    HapticFeedback.selectionClick();
    provider.selectLecture(secIdx, lesIdx);
  }

  void _toggleLectureCompletion(
    CourseLearningProvider provider,
    int lectureId,
  ) async {
    HapticFeedback.mediumImpact();
    final courseId = provider.course?.id ?? 0;
    final success = await provider.toggleLectureCompletion(
      lectureId,
      courseId: courseId,
    );
    if (!mounted) return;
    if (success) {
      // Also refresh EnrollmentProvider in background
      context.read<EnrollmentProvider>().fetchEnrollments();
      final isComp = provider.isLectureCompleted(lectureId);
      AppSnackbar.showSuccess(
        context,
        isComp
            ? context.loc.playerLessonMarkedCompleted
            : context.loc.playerLessonMarkedIncomplete,
      );
    }
  }

  void _playNextLesson(CourseLearningProvider provider) {
    HapticFeedback.selectionClick();
    final hasNext = provider.playNextLesson();
    if (hasNext) {
      setState(() {
        _simulatedSeconds = 0;
        _isPlaying = true;
      });
    } else {
      AppSnackbar.showSuccess(context, context.loc.lessonCompletedAll);
    }
  }

  void _playPreviousLesson(CourseLearningProvider provider) {
    HapticFeedback.selectionClick();
    final hasPrev = provider.playPreviousLesson();
    if (hasPrev) {
      setState(() {
        _simulatedSeconds = 0;
        _isPlaying = true;
      });
    }
  }

  void _addComment(CourseLearningProvider provider) async {
    final text = _commentController.text.trim();
    if (text.isEmpty) return;

    HapticFeedback.selectionClick();
    final success = await provider.addComment(text);
    if (!mounted) return;
    if (success) {
      _commentController.clear();
      FocusScope.of(context).unfocus();
      AppSnackbar.showSuccess(context, context.loc.playerCommentPostedSuccess);
    } else {
      AppSnackbar.showError(context, context.loc.playerCommentPostFailed);
    }
  }

  void _replyToComment(CourseLearningProvider provider, int commentId) async {
    final text = _replyController.text.trim();
    if (text.isEmpty) return;

    HapticFeedback.selectionClick();
    final success = await provider.replyToComment(commentId, text);
    if (!mounted) return;
    if (success) {
      _replyController.clear();
      setState(() => _replyingToCommentId = null);
      FocusScope.of(context).unfocus();
      AppSnackbar.showSuccess(context, context.loc.playerReplyPostedSuccess);
    } else {
      AppSnackbar.showError(context, context.loc.playerReplyPostFailed);
    }
  }

  @override
  Widget build(BuildContext context) {
    final provider = context.watch<CourseLearningProvider>();
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final isAr = context.isArabic;
    final bgColor = AppColors.getBackground(context);
    final cardBg = AppColors.getSurface(context);
    final borderColor = AppColors.getBorder(context);
    final textColor = AppColors.getTextPrimary(context);
    final textSubColor = AppColors.getTextSecondary(context);

    final course = provider.course;

    if (provider.isLoading && course == null) {
      return Scaffold(
        backgroundColor: bgColor,
        appBar: AppBar(
          backgroundColor: const Color(0xFF0F172A),
          foregroundColor: Colors.white,
          elevation: 0,
        ),
        body: _buildSkeletonLoading(cardBg, borderColor, isDark),
      );
    }

    if (course == null) {
      return Scaffold(
        backgroundColor: bgColor,
        appBar: AppBar(
          backgroundColor: const Color(0xFF0F172A),
          foregroundColor: Colors.white,
          elevation: 0,
        ),
        body: Center(
          child: Padding(
            padding: const EdgeInsets.all(24),
            child: Column(
              mainAxisAlignment: MainAxisAlignment.center,
              children: [
                const Icon(
                  Icons.school_outlined,
                  size: 64,
                  color: AppColors.primary,
                ),
                const SizedBox(height: 16),
                Text(
                  context.loc.playerCourseNotFound,
                  style: TextStyle(
                    fontSize: 16,
                    fontWeight: FontWeight.bold,
                    color: textColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
                const SizedBox(height: 8),
                Text(
                  provider.errorMessage ??
                      context.loc.playerCheckEnrollmentPrompt,
                  textAlign: TextAlign.center,
                  style: TextStyle(
                    fontSize: 12.5,
                    color: textSubColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
                const SizedBox(height: 20),
                SizedBox(
                  width: 180,
                  child: AppButton(
                    label: context.loc.playerReturnToCourses,
                    onPressed: () => Navigator.of(context).maybePop(),
                  ),
                ),
              ],
            ),
          ),
        ),
      );
    }

    final currentLecture = provider.currentLecture;
    _syncWithLecture(currentLecture);
    final isLectureCompleted =
        currentLecture != null &&
        provider.isLectureCompleted(currentLecture.id);

    final isLandscape =
        MediaQuery.orientationOf(context) == Orientation.landscape;
    if (isLandscape && currentLecture != null && !currentLecture.isArticle) {
      return PopScope(
        canPop: true,
        onPopInvokedWithResult: (didPop, result) {
          _videoController?.pause();
          _simulatedTimer?.cancel();
        },
        child: Scaffold(
          backgroundColor: Colors.black,
          body: FullScreenVideoPlayer(
            course: course,
            lecture: currentLecture,
            videoController: _videoController,
            isNativeVideo: _isNativeVideo,
            isBuffering: _isBuffering,
            isPlaying: _isPlaying,
            isMuted: _isMuted,
            playbackSpeed: _playbackSpeed,
            simulatedSeconds: _simulatedSeconds,
            simulatedTotalSeconds: _simulatedTotalSeconds,
            waveController: _waveController,
            isAr: isAr,
            onTogglePlayPause: _togglePlayPause,
            onSeekRelative: _seekRelative,
            onSeekTo: _seekTo,
            onSpeedChanged: _setPlaybackSpeed,
            onMuteChanged: _setMuted,
            onExitFullscreen: () async {
              try {
                await SystemChrome.setPreferredOrientations([
                  DeviceOrientation.portraitUp,
                ]);
                await SystemChrome.setEnabledSystemUIMode(
                  SystemUiMode.edgeToEdge,
                );
              } catch (_) {}
            },
          ),
        ),
      );
    }

    return PopScope(
      canPop: true,
      onPopInvokedWithResult: (didPop, result) {
        _videoController?.pause();
        _simulatedTimer?.cancel();
      },
      child: Scaffold(
        resizeToAvoidBottomInset: false,
        backgroundColor: bgColor,
        appBar: AppBar(
          backgroundColor: const Color(0xFF0F172A),
          foregroundColor: Colors.white,
          elevation: 0,
          centerTitle: false,
          leadingWidth: 52,
          leading: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 8),
            child: InkWell(
              onTap: () {
                _videoController?.pause();
                _simulatedTimer?.cancel();
                Navigator.of(context).maybePop();
              },
              borderRadius: BorderRadius.circular(10),
              child: Container(
                decoration: BoxDecoration(
                  color: Colors.white.withValues(alpha: 0.1),
                  borderRadius: BorderRadius.circular(10),
                ),
                child: Center(
                  child: Icon(
                    isAr
                        ? Icons.arrow_forward_rounded
                        : Icons.arrow_back_rounded,
                    color: Colors.white,
                    size: 18,
                  ),
                ),
              ),
            ),
          ),
          title: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisAlignment: MainAxisAlignment.center,
            children: [
              Text(
                course.title,
                style: const TextStyle(
                  fontSize: 11,
                  fontWeight: FontWeight.w500,
                  color: Color(0xFF94A3B8),
                  fontFamily: 'Tajawal',
                ),
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
              ),
              const SizedBox(height: 2),
              Text(
                currentLecture?.title ?? context.loc.playerWatchLecture,
                style: const TextStyle(
                  fontSize: 13,
                  fontWeight: FontWeight.bold,
                  color: Colors.white,
                  fontFamily: 'Tajawal',
                ),
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
              ),
            ],
          ),
          actions: [
            // Certificate button
            if (provider.certificate != null ||
                provider.progressPercentage >= 100)
              IconButton(
                tooltip: context.loc.playerCertificateTooltip,
                icon: const Icon(
                  Icons.workspace_premium_rounded,
                  color: Color(0xFFF59E0B),
                  size: 22,
                ),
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

            // Rating Action
            IconButton(
              tooltip: context.loc.playerRateCourseTooltip,
              icon: Icon(
                provider.myRating != null
                    ? Icons.star_rounded
                    : Icons.star_outline_rounded,
                color: const Color(0xFFF59E0B),
                size: 22,
              ),
              onPressed: () {
                _tabController.animateTo(3);
              },
            ),

            // Share / Info Action
            IconButton(
              tooltip: context.loc.courseShareCopied,
              icon: const Icon(
                Icons.share_outlined,
                color: Colors.white,
                size: 20,
              ),
              onPressed: () {
                AppSnackbar.showSuccess(context, context.loc.lessonLinkCopied);
              },
            ),
            const SizedBox(width: 4),
          ],
        ),
        body: Column(
          children: [
            // 1. Interactive Video / Article Player (16:9 Aspect Ratio)
            _buildPlayerArea(course, currentLecture, isDark, isAr),

            // 2. Tabs Bar (Lessons, Overview, Q&A, Reviews)
            _buildPlayerTabs(
              cardBg,
              borderColor,
              textColor,
              textSubColor,
              isAr,
            ),

            // 3. Tab Views
            Expanded(
              child: TabBarView(
                controller: _tabController,
                children: [
                  _buildCurriculumTabView(
                    provider,
                    course,
                    cardBg,
                    borderColor,
                    textColor,
                    textSubColor,
                    isDark,
                    isAr,
                  ),
                  _buildOverviewTabView(
                    provider,
                    course,
                    cardBg,
                    borderColor,
                    textColor,
                    textSubColor,
                    isDark,
                    isAr,
                  ),
                  _buildQnATabView(
                    provider,
                    cardBg,
                    borderColor,
                    textColor,
                    textSubColor,
                    isDark,
                    isAr,
                  ),
                  _buildCourseRatingsTabView(
                    provider,
                    course,
                    cardBg,
                    borderColor,
                    textColor,
                    textSubColor,
                    isDark,
                    isAr,
                  ),
                ],
              ),
            ),

            // 4. Bottom Previous / Next Lesson Bar
            _buildBottomPlayerNavBar(
              provider,
              currentLecture,
              isLectureCompleted,
              cardBg,
              borderColor,
              textColor,
              textSubColor,
              isDark,
              isAr,
            ),
          ],
        ),
      ),
    );
  }

  // ================= 1. PLAYER AREA (VIDEO / ARTICLE) =================
  Widget _buildPlayerArea(
    CourseDetailsModel course,
    CourseLectureModel? lecture,
    bool isDark,
    bool isAr,
  ) {
    if (lecture == null) {
      return AspectRatio(
        aspectRatio: 16 / 9,
        child: Container(
          color: const Color(0xFF0F172A),
          child: const Center(
            child: Icon(Icons.school_rounded, color: Colors.white54, size: 48),
          ),
        ),
      );
    }

    // A. Article Lecture
    if (lecture.isArticle) {
      return AspectRatio(
        aspectRatio: 16 / 9,
        child: Container(
          decoration: const BoxDecoration(
            gradient: LinearGradient(
              colors: [Color(0xFF064E3B), Color(0xFF065F46)],
              begin: Alignment.topLeft,
              end: Alignment.bottomRight,
            ),
          ),
          padding: const EdgeInsets.all(16),
          child: Column(
            mainAxisAlignment: MainAxisAlignment.center,
            children: [
              Container(
                width: 48,
                height: 48,
                decoration: BoxDecoration(
                  color: Colors.white.withValues(alpha: 0.15),
                  shape: BoxShape.circle,
                ),
                child: const Icon(
                  Icons.article_rounded,
                  color: Colors.white,
                  size: 28,
                ),
              ),
              const SizedBox(height: 8),
              Text(
                lecture.title,
                style: const TextStyle(
                  color: Colors.white,
                  fontSize: 14,
                  fontWeight: FontWeight.bold,
                  fontFamily: 'Tajawal',
                ),
                textAlign: TextAlign.center,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
              ),
              const SizedBox(height: 4),
              Row(
                mainAxisAlignment: MainAxisAlignment.center,
                children: [
                  const Icon(
                    Icons.menu_book_rounded,
                    color: Colors.white70,
                    size: 14,
                  ),
                  const SizedBox(width: 4),
                  Text(
                    context.loc.playerReadingArticleBadge,
                    style: const TextStyle(
                      color: Colors.white70,
                      fontSize: 11,
                      fontFamily: 'Tajawal',
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 10),
              Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 12,
                  vertical: 4,
                ),
                decoration: BoxDecoration(
                  color: Colors.white.withValues(alpha: 0.2),
                  borderRadius: BorderRadius.circular(20),
                ),
                child: Text(
                  context.loc.playerReadFullTextBelow,
                  style: const TextStyle(
                    color: Colors.white,
                    fontSize: 11,
                    fontWeight: FontWeight.bold,
                    fontFamily: 'Tajawal',
                  ),
                ),
              ),
            ],
          ),
        ),
      );
    }

    // Current position and total duration in seconds
    double currentPosSeconds = 0.0;
    double totalDurationSeconds = 300.0;
    if (_isNativeVideo &&
        _videoController != null &&
        _videoController!.value.isInitialized) {
      currentPosSeconds =
          _videoController!.value.position.inMilliseconds / 1000.0;
      totalDurationSeconds =
          _videoController!.value.duration.inMilliseconds / 1000.0;
      if (totalDurationSeconds <= 0) totalDurationSeconds = 300.0;
    } else {
      currentPosSeconds = _simulatedSeconds;
      totalDurationSeconds = _simulatedTotalSeconds > 0
          ? _simulatedTotalSeconds
          : 300.0;
    }

    // B. Video Lecture with Full Controls
    return AspectRatio(
      aspectRatio: 16 / 9,
      child: GestureDetector(
        onTap: () {
          setState(() => _showControls = !_showControls);
          if (_showControls) _resetControlsTimer();
        },
        behavior: HitTestBehavior.opaque,
        child: Container(
          color: Colors.black,
          child: Stack(
            alignment: Alignment.center,
            children: [
              // 1. Native Video Surface
              if (_isNativeVideo &&
                  _videoController != null &&
                  _videoController!.value.isInitialized)
                Center(
                  child: AspectRatio(
                    aspectRatio: _videoController!.value.aspectRatio > 0
                        ? _videoController!.value.aspectRatio
                        : (16 / 9),
                    child: VideoPlayer(_videoController!),
                  ),
                )
              else ...[
                // Video Background / Thumbnail fallback
                if (course.thumbnailUrl.isNotEmpty)
                  Opacity(
                    opacity: 0.45,
                    child: AppNetworkImage(
                      url: course.thumbnailUrl,
                      fit: BoxFit.cover,
                      width: double.infinity,
                      height: double.infinity,
                      errorWidget: const SizedBox.shrink(),
                    ),
                  ),

                // Equalizer Pulse when playing simulated video
                if (_isPlaying && !_isBuffering)
                  Positioned(
                    bottom: 48,
                    right: isAr ? 14 : null,
                    left: isAr ? null : 14,
                    child: AnimatedBuilder(
                      animation: _waveController,
                      builder: (context, _) {
                        return Row(
                          children: List.generate(5, (index) {
                            final height =
                                6.0 +
                                14.0 *
                                    ((index % 2 == 0
                                        ? _waveController.value
                                        : 1.0 - _waveController.value));
                            return Container(
                              margin: const EdgeInsets.symmetric(
                                horizontal: 1.5,
                              ),
                              width: 3.5,
                              height: height,
                              decoration: BoxDecoration(
                                color: AppColors.primary.withValues(alpha: 0.9),
                                borderRadius: BorderRadius.circular(2),
                              ),
                            );
                          }),
                        );
                      },
                    ),
                  ),
              ],

              // 2. Buffering Spinner
              if (_isBuffering)
                const Center(
                  child: CircularProgressIndicator(
                    color: AppColors.primary,
                    strokeWidth: 3,
                  ),
                ),

              // 3. Mini Play/Pause Indicator when controls hidden
              if (!_showControls && !_isBuffering)
                Center(
                  child: AnimatedOpacity(
                    duration: const Duration(milliseconds: 300),
                    opacity: _isPlaying ? 0.0 : 0.85,
                    child: Container(
                      width: 50,
                      height: 50,
                      decoration: BoxDecoration(
                        color: Colors.black.withValues(alpha: 0.6),
                        shape: BoxShape.circle,
                      ),
                      child: const Icon(
                        Icons.play_arrow_rounded,
                        size: 34,
                        color: Colors.white,
                      ),
                    ),
                  ),
                ),

              // Offline Playback Mode Badge
              if (_isOfflinePlayback)
                Positioned(
                  top: 10,
                  right: isAr ? 12 : null,
                  left: isAr ? null : 12,
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 3.5,
                    ),
                    decoration: BoxDecoration(
                      color: const Color(0xFF059669).withValues(alpha: 0.9),
                      borderRadius: BorderRadius.circular(16),
                      boxShadow: [
                        BoxShadow(
                          color: Colors.black.withValues(alpha: 0.35),
                          blurRadius: 6,
                          offset: const Offset(0, 2),
                        ),
                      ],
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        const Icon(
                          Icons.offline_bolt_rounded,
                          color: Colors.white,
                          size: 13,
                        ),
                        const SizedBox(width: 4),
                        Text(
                          isAr ? 'ط£ظˆظپظ„ط§ظٹظ† ط¨ط¯ظˆظ† ط¥ظ†طھط±ظ†طھ' : 'Offline Mode',
                          style: const TextStyle(
                            color: Colors.white,
                            fontSize: 10,
                            fontWeight: FontWeight.bold,
                            fontFamily: 'Tajawal',
                          ),
                        ),
                      ],
                    ),
                  ),
                ),

              // 4. Full Controls Overlay
              if (_showControls && !_isBuffering) ...[
                Container(color: Colors.black.withValues(alpha: 0.45)),

                // Center Controls: Rewind 10s | Play/Pause | Forward 10s
                Row(
                  mainAxisAlignment: MainAxisAlignment.center,
                  children: [
                    IconButton(
                      icon: const Icon(
                        Icons.replay_10_rounded,
                        color: Colors.white,
                        size: 30,
                      ),
                      onPressed: () => _seekRelative(-10),
                    ),
                    const SizedBox(width: 24),
                    GestureDetector(
                      onTap: _togglePlayPause,
                      child: Container(
                        width: 54,
                        height: 54,
                        decoration: BoxDecoration(
                          color: AppColors.primary,
                          shape: BoxShape.circle,
                          boxShadow: [
                            BoxShadow(
                              color: AppColors.primary.withValues(alpha: 0.5),
                              blurRadius: 16,
                              offset: const Offset(0, 4),
                            ),
                          ],
                        ),
                        child: Icon(
                          _isPlaying
                              ? Icons.pause_rounded
                              : Icons.play_arrow_rounded,
                          color: Colors.white,
                          size: 34,
                        ),
                      ),
                    ),
                    const SizedBox(width: 24),
                    IconButton(
                      icon: const Icon(
                        Icons.forward_10_rounded,
                        color: Colors.white,
                        size: 30,
                      ),
                      onPressed: () => _seekRelative(10),
                    ),
                  ],
                ),

                // Bottom Timeline Scrubber, Speed, Mute & Fullscreen
                Positioned(
                  bottom: 6,
                  left: 10,
                  right: 10,
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      SliderTheme(
                        data: SliderTheme.of(context).copyWith(
                          trackHeight: 3,
                          thumbShape: const RoundSliderThumbShape(
                            enabledThumbRadius: 6,
                          ),
                          overlayShape: const RoundSliderOverlayShape(
                            overlayRadius: 10,
                          ),
                          activeTrackColor: AppColors.primary,
                          inactiveTrackColor: Colors.white.withValues(
                            alpha: 0.3,
                          ),
                          thumbColor: Colors.white,
                        ),
                        child: Slider(
                          value: currentPosSeconds.clamp(
                            0.0,
                            totalDurationSeconds,
                          ),
                          max: totalDurationSeconds > 0
                              ? totalDurationSeconds
                              : 300.0,
                          onChanged: (val) => _seekTo(val),
                        ),
                      ),
                      Padding(
                        padding: const EdgeInsets.symmetric(horizontal: 6),
                        child: Row(
                          children: [
                            Text(
                              '${_formatDuration(currentPosSeconds)} / ${_formatDuration(totalDurationSeconds)}',
                              style: const TextStyle(
                                color: Colors.white,
                                fontSize: 10.5,
                                fontFamily: 'Inter',
                              ),
                            ),
                            const Spacer(),
                            // Speed Pill
                            GestureDetector(
                              onTap: _toggleSpeed,
                              child: Container(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 7,
                                  vertical: 2.5,
                                ),
                                decoration: BoxDecoration(
                                  color: Colors.white.withValues(alpha: 0.22),
                                  borderRadius: BorderRadius.circular(10),
                                ),
                                child: Text(
                                  '${_playbackSpeed}x',
                                  style: const TextStyle(
                                    color: Colors.white,
                                    fontSize: 10.5,
                                    fontWeight: FontWeight.bold,
                                    fontFamily: 'Inter',
                                  ),
                                ),
                              ),
                            ),
                            const SizedBox(width: 8),
                            // Mute Toggle
                            GestureDetector(
                              onTap: _toggleMute,
                              child: Container(
                                padding: const EdgeInsets.all(4),
                                decoration: BoxDecoration(
                                  color: Colors.white.withValues(alpha: 0.2),
                                  shape: BoxShape.circle,
                                ),
                                child: Icon(
                                  _isMuted
                                      ? Icons.volume_off_rounded
                                      : Icons.volume_up_rounded,
                                  color: Colors.white,
                                  size: 14,
                                ),
                              ),
                            ),
                            const SizedBox(width: 8),
                            // Fullscreen Button
                            GestureDetector(
                              onTap: () => _openFullScreen(
                                context,
                                course,
                                lecture,
                                isAr,
                              ),
                              child: Container(
                                padding: const EdgeInsets.all(4),
                                decoration: BoxDecoration(
                                  color: Colors.white.withValues(alpha: 0.2),
                                  borderRadius: BorderRadius.circular(4),
                                ),
                                child: const Icon(
                                  Icons.fullscreen_rounded,
                                  color: Colors.white,
                                  size: 18,
                                ),
                              ),
                            ),
                          ],
                        ),
                      ),
                    ],
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }

  // ================= 2. PLAYER TABS =================
  Widget _buildPlayerTabs(
    Color cardBg,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isAr,
  ) {
    return Container(
      decoration: BoxDecoration(
        color: cardBg,
        border: Border(bottom: BorderSide(color: borderColor, width: 1)),
      ),
      child: TabBar(
        controller: _tabController,
        isScrollable: false,
        labelPadding: EdgeInsets.zero,
        labelColor: AppColors.primary,
        unselectedLabelColor: textSubColor,
        indicatorColor: AppColors.primary,
        indicatorWeight: 2.5,
        labelStyle: const TextStyle(
          fontSize: 12.5,
          fontWeight: FontWeight.bold,
          fontFamily: 'Tajawal',
        ),
        unselectedLabelStyle: const TextStyle(
          fontSize: 12,
          fontWeight: FontWeight.normal,
          fontFamily: 'Tajawal',
        ),
        tabs: [
          Tab(text: context.loc.playerTabLessons),
          Tab(text: context.loc.playerTabOverview),
          Tab(text: context.loc.playerTabQnA),
          Tab(text: context.loc.playerTabReviews),
        ],
      ),
    );
  }

  // ================= 3. TAB 1: CURRICULUM =================
  Widget _buildCurriculumTabView(
    CourseLearningProvider provider,
    CourseDetailsModel course,
    Color cardBg,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isDark,
    bool isAr,
  ) {
    if (course.sections.isEmpty) {
      return Center(
        child: Text(
          context.loc.playerNoSectionsAvailable,
          style: TextStyle(
            fontSize: 13,
            color: textSubColor,
            fontFamily: 'Tajawal',
          ),
        ),
      );
    }

    return ListView.builder(
      physics: const BouncingScrollPhysics(),
      padding: const EdgeInsets.only(bottom: 20),
      itemCount: course.sections.length,
      itemBuilder: (context, secIdx) {
        final section = course.sections[secIdx];
        final isCurrentSection = secIdx == provider.currentSectionIndex;

        return Theme(
          data: Theme.of(context).copyWith(dividerColor: Colors.transparent),
          child: ExpansionTile(
            initiallyExpanded: isCurrentSection,
            backgroundColor: cardBg,
            collapsedBackgroundColor: cardBg,
            tilePadding: const EdgeInsets.symmetric(
              horizontal: 16,
              vertical: 4,
            ),
            title: Text(
              section.title,
              style: TextStyle(
                fontSize: 13,
                fontWeight: FontWeight.bold,
                color: textColor,
                fontFamily: 'Tajawal',
              ),
            ),
            subtitle: Text(
              '${section.getFormattedDuration(context)} â€¢ ${context.loc.playerLessonsCount(section.lectures.length.toString())}',
              style: TextStyle(
                fontSize: 11,
                color: textSubColor,
                fontFamily: 'Tajawal',
              ),
            ),
            children: [
              for (
                int lesIdx = 0;
                lesIdx < section.lectures.length;
                lesIdx++
              ) ...[
                _buildCurriculumLectureTile(
                  provider,
                  secIdx,
                  lesIdx,
                  cardBg,
                  textColor,
                  textSubColor,
                  isDark,
                  isAr,
                ),
                Divider(
                  height: 1,
                  color: isDark
                      ? AppColors.darkDivider
                      : const Color(0xFFF1F5F9),
                  indent: 54,
                ),
              ],
            ],
          ),
        );
      },
    );
  }

  Widget _buildCurriculumLectureTile(
    CourseLearningProvider provider,
    int secIdx,
    int lesIdx,
    Color cardBg,
    Color textColor,
    Color textSubColor,
    bool isDark,
    bool isAr,
  ) {
    final section = provider.course!.sections[secIdx];
    final lecture = section.lectures[lesIdx];
    final isSelected =
        secIdx == provider.currentSectionIndex &&
        lesIdx == provider.currentLectureIndex;
    final isCompleted = provider.isLectureCompleted(lecture.id);

    return Container(
      color: isSelected
          ? (isDark ? AppColors.darkSurfaceMuted : const Color(0xFFEFF4FF))
          : cardBg,
      child: ListTile(
        onTap: () => _selectLecture(provider, secIdx, lesIdx),
        contentPadding: const EdgeInsets.symmetric(horizontal: 14, vertical: 2),
        leading: GestureDetector(
          onTap: () => _toggleLectureCompletion(provider, lecture.id),
          child: Icon(
            isCompleted
                ? Icons.check_box_rounded
                : Icons.check_box_outline_blank_rounded,
            color: isCompleted
                ? const Color(0xFF059669)
                : const Color(0xFF94A3B8),
            size: 22,
          ),
        ),
        title: Text(
          lecture.title,
          style: TextStyle(
            fontSize: 12.5,
            fontWeight: isSelected ? FontWeight.bold : FontWeight.w500,
            color: isSelected ? AppColors.primary : textColor,
            fontFamily: 'Tajawal',
          ),
        ),
        subtitle: Row(
          children: [
            Icon(
              lecture.isArticle
                  ? Icons.article_outlined
                  : Icons.play_circle_outline_rounded,
              size: 13,
              color: textSubColor,
            ),
            const SizedBox(width: 4),
            Text(
              lecture.formattedDuration,
              style: TextStyle(
                fontSize: 10.5,
                color: textSubColor,
                fontFamily: 'Tajawal',
              ),
            ),
          ],
        ),
        trailing: Consumer<DownloadProvider>(
          builder: (context, downloadProvider, _) {
            final isDownloaded = downloadProvider.isLectureDownloaded(lecture.id);
            final isDownloading = downloadProvider.isLectureDownloading(lecture.id);
            final progress = downloadProvider.getLectureProgress(lecture.id);

            return Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                if (isSelected)
                  Container(
                    margin: const EdgeInsets.symmetric(horizontal: 4),
                    padding: const EdgeInsets.symmetric(
                      horizontal: 7,
                      vertical: 2,
                    ),
                    decoration: BoxDecoration(
                      color: AppColors.primary,
                      borderRadius: BorderRadius.circular(10),
                    ),
                    child: Text(
                      context.loc.playerPlayingBadge,
                      style: const TextStyle(
                        color: Colors.white,
                        fontSize: 9.5,
                        fontWeight: FontWeight.bold,
                        fontFamily: 'Tajawal',
                      ),
                    ),
                  ),
                if (lecture.isVideo &&
                    lecture.videoUrl != null &&
                    lecture.videoUrl!.isNotEmpty) ...[
                  if (isDownloading)
                    GestureDetector(
                      onTap: () {
                        downloadProvider.cancelLectureDownload(lecture.id);
                        AppSnackbar.show(
                          context,
                          isAr ? 'طھظ… ط¥ظ„ط؛ط§ط، ط§ظ„طھظ†ط²ظٹظ„' : 'Download cancelled',
                        );
                      },
                      child: Padding(
                        padding: const EdgeInsets.symmetric(horizontal: 4.0),
                        child: Stack(
                          alignment: Alignment.center,
                          children: [
                            SizedBox(
                              width: 26,
                              height: 26,
                              child: CircularProgressIndicator(
                                value: progress > 0 ? progress : null,
                                strokeWidth: 2.5,
                                color: AppColors.primary,
                              ),
                            ),
                            const Icon(
                              Icons.close_rounded,
                              size: 13,
                              color: AppColors.primary,
                            ),
                          ],
                        ),
                      ),
                    )
                  else if (isDownloaded)
                    GestureDetector(
                      onTap: () => _showDownloadedLectureSheet(
                        context,
                        lecture,
                        downloadProvider,
                        isAr,
                        isDark,
                      ),
                      child: const Padding(
                        padding: EdgeInsets.symmetric(horizontal: 4.0),
                        child: Icon(
                          Icons.download_done_rounded,
                          color: Color(0xFF059669),
                          size: 22,
                        ),
                      ),
                    )
                  else
                    IconButton(
                      icon: const Icon(
                        Icons.download_for_offline_outlined,
                        size: 22,
                      ),
                      color: textSubColor,
                      padding: const EdgeInsets.all(4),
                      constraints: const BoxConstraints(),
                      tooltip: isAr ? 'طھظ†ط²ظٹظ„ ط§ظ„ظ…ط­ط§ط¶ط±ط©' : 'Download lesson',
                      onPressed: () async {
                        AppSnackbar.show(
                          context,
                          isAr
                              ? 'ط¬ط§ط±ظٹ ط¨ط¯ط، طھظ†ط²ظٹظ„ ط§ظ„ظ…ط­ط§ط¶ط±ط©...'
                              : 'Starting download...',
                        );
                        final success =
                            await downloadProvider.downloadLecture(
                              lecture: lecture,
                              courseId: provider.course!.id,
                              courseTitle: provider.course!.title,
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
                    ),
                ],
              ],
            );
          },
        ),
      ),
    );
  }

  void _showDownloadedLectureSheet(
    BuildContext context,
    CourseLectureModel lecture,
    DownloadProvider downloadProvider,
    bool isAr,
    bool isDark,
  ) {
    HapticFeedback.lightImpact();
    final cardBg = isDark ? AppColors.darkSurface : Colors.white;
    final textColor = isDark ? AppColors.darkTextPrimary : AppColors.textPrimary;
    final textSubColor = isDark ? AppColors.darkTextSecondary : AppColors.textSecondary;
    final item = downloadProvider.allCompletedDownloads.firstWhere(
      (i) => i.id == DownloadProvider.lectureId(lecture.id),
      orElse: () => downloadProvider.downloadedLectures.first,
    );

    showModalBottomSheet(
      context: context,
      backgroundColor: cardBg,
      shape: const RoundedRectangleBorder(
        borderRadius: BorderRadius.vertical(top: Radius.circular(24)),
      ),
      builder: (ctx) => SafeArea(
        child: Padding(
          padding: const EdgeInsets.all(20),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Center(
                child: Container(
                  width: 40,
                  height: 4,
                  decoration: BoxDecoration(
                    color: isDark ? Colors.white24 : Colors.black12,
                    borderRadius: BorderRadius.circular(2),
                  ),
                ),
              ),
              const SizedBox(height: 16),
              Row(
                children: [
                  Container(
                    padding: const EdgeInsets.all(10),
                    decoration: BoxDecoration(
                      color: const Color(0xFF059669).withValues(alpha: 0.12),
                      borderRadius: BorderRadius.circular(12),
                    ),
                    child: const Icon(
                      Icons.offline_pin_rounded,
                      color: Color(0xFF059669),
                      size: 24,
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          lecture.title,
                          style: TextStyle(
                            fontSize: 14,
                            fontWeight: FontWeight.bold,
                            color: textColor,
                            fontFamily: 'Tajawal',
                          ),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                        const SizedBox(height: 2),
                        Text(
                          '${isAr ? 'ط§ظ„ط­ط¬ظ…' : 'Size'}: ${item.formattedSize} â€¢ ${isAr ? 'ط¬ط§ظ‡ط²ط© ظ„ظ„ظ…ط´ط§ظ‡ط¯ط© ط¨ط¯ظˆظ† ط¥ظ†طھط±ظ†طھ' : 'Ready for offline playback'}',
                          style: TextStyle(
                            fontSize: 11.5,
                            color: textSubColor,
                            fontFamily: 'Tajawal',
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 20),
              AppButton(
                text: isAr ? 'ط­ط°ظپ ظ…ظ† ط§ظ„طھظ†ط²ظٹظ„ط§طھ ط§ظ„ظ…ط­ظ„ظٹط©' : 'Delete Download',
                outlined: true,
                textColor: Colors.redAccent,
                icon: Icons.delete_outline_rounded,
                onPressed: () async {
                  Navigator.pop(ctx);
                  await downloadProvider.deleteLectureDownload(lecture.id);
                  if (context.mounted) {
                    AppSnackbar.show(
                      context,
                      isAr ? 'طھظ… ط­ط°ظپ طھظ†ط²ظٹظ„ ط§ظ„ظ…ط­ط§ط¶ط±ط© ط¨ظ†ط¬ط§ط­' : 'Download deleted',
                    );
                  }
                },
              ),
            ],
          ),
        ),
      ),
    );
  }

  // ================= 4. TAB 2: OVERVIEW =================
  Widget _buildOverviewTabView(
    CourseLearningProvider provider,
    CourseDetailsModel course,
    Color cardBg,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isDark,
    bool isAr,
  ) {
    return LessonPlayerOverviewTab(
      provider: provider,
      course: course,
      cardBg: cardBg,
      borderColor: borderColor,
      textColor: textColor,
      textSubColor: textSubColor,
      isDark: isDark,
      isAr: isAr,
      onShowDownloadedLectureSheet: _showDownloadedLectureSheet,
    );
  }

  // ================= 5. TAB 3: Q&A / DISCUSSIONS =================
  Widget _buildQnATabView(
    CourseLearningProvider provider,
    Color cardBg,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isDark,
    bool isAr,
  ) {
    final allComments = provider.comments;

    return Column(
      children: [
        // 1. Discussions Count Header
        Container(
          width: double.infinity,
          padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
          decoration: BoxDecoration(
            color: cardBg,
            border: Border(bottom: BorderSide(color: borderColor)),
          ),
          child: Text(
            context.loc.playerDiscussionsCount(allComments.length.toString()),
            style: TextStyle(
              fontSize: 12.5,
              fontWeight: FontWeight.bold,
              color: textColor,
              fontFamily: 'Tajawal',
            ),
          ),
        ),

        // 2. Simple & Clean Add Question Input Box
        Container(
          padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
          decoration: BoxDecoration(
            color: cardBg,
            border: Border(bottom: BorderSide(color: borderColor)),
          ),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.center,
            children: [
              Expanded(
                child: Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 12,
                    vertical: 2,
                  ),
                  decoration: BoxDecoration(
                    color: isDark
                        ? AppColors.darkBackground
                        : const Color(0xFFF1F5F9),
                    borderRadius: BorderRadius.circular(10),
                    border: Border.all(
                      color: borderColor.withValues(alpha: 0.6),
                    ),
                  ),
                  child: TextField(
                    controller: _commentController,
                    minLines: 1,
                    maxLines: 3,
                    style: TextStyle(
                      fontSize: 12.5,
                      color: textColor,
                      fontFamily: 'Tajawal',
                    ),
                    decoration: InputDecoration(
                      hintText: context.loc.playerAskQuestionHint,
                      hintStyle: TextStyle(
                        fontSize: 12,
                        color: textSubColor,
                        fontFamily: 'Tajawal',
                      ),
                      border: InputBorder.none,
                      isDense: true,
                      contentPadding: const EdgeInsets.symmetric(vertical: 8),
                    ),
                  ),
                ),
              ),
              const SizedBox(width: 8),
              AppButton(
                text: context.loc.playerPostBtn,
                width: null,
                height: 38,
                fontSize: 12,
                borderRadius: 10,
                padding: const EdgeInsets.symmetric(horizontal: 16),
                isLoading: provider.isSubmittingComment,
                onPressed: () => _addComment(provider),
              ),
            ],
          ),
        ),

        // 3. Comments List
        Expanded(
          child: provider.isLoadingComments && allComments.isEmpty
              ? const Center(
                  child: CircularProgressIndicator(color: AppColors.primary),
                )
              : allComments.isEmpty
              ? Center(
                  child: Padding(
                    padding: const EdgeInsets.all(24),
                    child: Column(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        Icon(
                          Icons.forum_outlined,
                          size: 44,
                          color: textSubColor.withValues(alpha: 0.4),
                        ),
                        const SizedBox(height: 10),
                        Text(
                          context.loc.playerNoDiscussionsTitle,
                          style: TextStyle(
                            fontSize: 13.5,
                            fontWeight: FontWeight.bold,
                            color: textColor,
                            fontFamily: 'Tajawal',
                          ),
                        ),
                        const SizedBox(height: 4),
                        Text(
                          context.loc.playerNoDiscussionsSubtitle,
                          style: TextStyle(
                            fontSize: 11.5,
                            color: textSubColor,
                            fontFamily: 'Tajawal',
                          ),
                        ),
                      ],
                    ),
                  ),
                )
              : ListView.separated(
                  physics: const BouncingScrollPhysics(),
                  padding: const EdgeInsets.all(14),
                  itemCount: allComments.length,
                  separatorBuilder: (_, _) => const SizedBox(height: 12),
                  itemBuilder: (context, index) {
                    final comment = allComments[index];
                    return _buildCommentCard(
                      provider,
                      comment,
                      cardBg,
                      borderColor,
                      textColor,
                      textSubColor,
                      isDark,
                      isAr,
                    );
                  },
                ),
        ),
      ],
    );
  }

  Widget _buildCommentCard(
    CourseLearningProvider provider,
    LectureCommentModel comment,
    Color cardBg,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isDark,
    bool isAr,
  ) {
    final isReplying = _replyingToCommentId == comment.id;

    return Container(
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: cardBg,
        borderRadius: BorderRadius.circular(14),
        border: Border.all(color: borderColor),
        boxShadow: [
          BoxShadow(
            color: Colors.black.withValues(alpha: isDark ? 0.15 : 0.02),
            blurRadius: 6,
            offset: const Offset(0, 2),
          ),
        ],
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          // Header: Avatar, Name, Instructor Badge, Time
          Row(
            children: [
              AppNetworkImage(
                url: comment.formattedAvatarUrl,
                width: 30,
                height: 30,
                shape: BoxShape.circle,
                errorWidget: Container(
                  width: 30,
                  height: 30,
                  decoration: BoxDecoration(
                    color: isDark
                        ? AppColors.darkSurfaceMuted
                        : const Color(0xFFEFF4FF),
                    shape: BoxShape.circle,
                  ),
                  child: Center(
                    child: Text(
                      comment.userName.isNotEmpty
                          ? comment.userName[0].toUpperCase()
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
              const SizedBox(width: 8),
              Expanded(
                child: Row(
                  children: [
                    Flexible(
                      child: Text(
                        comment.userName,
                        style: TextStyle(
                          fontSize: 12.5,
                          fontWeight: FontWeight.bold,
                          fontFamily: 'Tajawal',
                          color: textColor,
                        ),
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                      ),
                    ),
                    if (comment.isInstructorReply) ...[
                      const SizedBox(width: 6),
                      Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 5,
                          vertical: 1.5,
                        ),
                        decoration: BoxDecoration(
                          color: AppColors.primary.withValues(alpha: 0.15),
                          borderRadius: BorderRadius.circular(4),
                        ),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            const Icon(
                              Icons.verified_rounded,
                              size: 10,
                              color: AppColors.primary,
                            ),
                            const SizedBox(width: 3),
                            Text(
                              context.loc.playerInstructorBadge,
                              style: const TextStyle(
                                fontSize: 9,
                                fontWeight: FontWeight.bold,
                                color: AppColors.primary,
                                fontFamily: 'Tajawal',
                              ),
                            ),
                          ],
                        ),
                      ),
                    ],
                  ],
                ),
              ),
              Text(
                comment.displayTimeAgo,
                style: TextStyle(
                  fontSize: 10,
                  color: textSubColor,
                  fontFamily: 'Inter',
                ),
              ),
            ],
          ),
          const SizedBox(height: 9),
          // Question Content
          Text(
            comment.content,
            style: TextStyle(
              fontSize: 12.5,
              color: textColor,
              fontFamily: 'Tajawal',
              height: 1.4,
            ),
          ),
          const SizedBox(height: 10),
          // Action Buttons: Reply button & replies count
          Row(
            children: [
              // Reply Button
              InkWell(
                onTap: () {
                  HapticFeedback.selectionClick();
                  setState(() {
                    _replyingToCommentId = isReplying ? null : comment.id;
                  });
                },
                borderRadius: BorderRadius.circular(8),
                child: Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 10,
                    vertical: 4.5,
                  ),
                  decoration: BoxDecoration(
                    color: isReplying
                        ? AppColors.primary.withValues(alpha: 0.15)
                        : (isDark
                              ? AppColors.darkBackground
                              : const Color(0xFFF1F5F9)),
                    borderRadius: BorderRadius.circular(8),
                    border: Border.all(
                      color: isReplying ? AppColors.primary : borderColor,
                    ),
                  ),
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Icon(
                        isReplying ? Icons.close_rounded : Icons.reply_rounded,
                        size: 14,
                        color: AppColors.primary,
                      ),
                      const SizedBox(width: 4),
                      Text(
                        isReplying
                            ? context.loc.playerCancelReply
                            : context.loc.playerReplyAction,
                        style: const TextStyle(
                          fontSize: 11,
                          fontWeight: FontWeight.bold,
                          color: AppColors.primary,
                          fontFamily: 'Tajawal',
                        ),
                      ),
                    ],
                  ),
                ),
              ),
              if (comment.replies.isNotEmpty) ...[
                const Spacer(),
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 3,
                  ),
                  decoration: BoxDecoration(
                    color: isDark
                        ? AppColors.darkBackground
                        : const Color(0xFFF1F5F9),
                    borderRadius: BorderRadius.circular(8),
                  ),
                  child: Text(
                    context.loc.playerRepliesCount(
                      comment.replies.length.toString(),
                    ),
                    style: TextStyle(
                      fontSize: 10.5,
                      fontWeight: FontWeight.bold,
                      color: textSubColor,
                      fontFamily: 'Tajawal',
                    ),
                  ),
                ),
              ],
            ],
          ),

          // Replies Thread List
          if (comment.replies.isNotEmpty) ...[
            const SizedBox(height: 12),
            Container(
              padding: const EdgeInsets.all(12),
              decoration: BoxDecoration(
                color: isDark
                    ? AppColors.darkBackground
                    : const Color(0xFFF8FAFC),
                borderRadius: BorderRadius.circular(10),
                border: Border.all(color: borderColor),
              ),
              child: Column(
                children: comment.replies.map((reply) {
                  return Padding(
                    padding: const EdgeInsets.only(bottom: 10),
                    child: Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        CircleAvatar(
                          radius: 12,
                          backgroundColor: AppColors.primary.withValues(
                            alpha: 0.12,
                          ),
                          child: Text(
                            reply.userName.isNotEmpty
                                ? reply.userName[0].toUpperCase()
                                : 'R',
                            style: const TextStyle(
                              fontSize: 10,
                              fontWeight: FontWeight.bold,
                              color: AppColors.primary,
                            ),
                          ),
                        ),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Row(
                                children: [
                                  Text(
                                    reply.userName,
                                    style: TextStyle(
                                      fontSize: 11.5,
                                      fontWeight: FontWeight.bold,
                                      color: textColor,
                                      fontFamily: 'Tajawal',
                                    ),
                                  ),
                                  if (reply.isInstructorReply) ...[
                                    const SizedBox(width: 4),
                                    Container(
                                      padding: const EdgeInsets.symmetric(
                                        horizontal: 4,
                                        vertical: 1,
                                      ),
                                      decoration: BoxDecoration(
                                        color: AppColors.primary.withValues(
                                          alpha: 0.15,
                                        ),
                                        borderRadius: BorderRadius.circular(4),
                                      ),
                                      child: Text(
                                        context.loc.playerInstructorBadge,
                                        style: const TextStyle(
                                          fontSize: 8.5,
                                          fontWeight: FontWeight.bold,
                                          color: AppColors.primary,
                                          fontFamily: 'Tajawal',
                                        ),
                                      ),
                                    ),
                                  ],
                                ],
                              ),
                              const SizedBox(height: 2),
                              Text(
                                reply.content,
                                style: TextStyle(
                                  fontSize: 11.5,
                                  color: textColor,
                                  fontFamily: 'Tajawal',
                                  height: 1.35,
                                ),
                              ),
                            ],
                          ),
                        ),
                      ],
                    ),
                  );
                }).toList(),
              ),
            ),
          ],

          // Inline Reply Input Box
          if (isReplying) ...[
            const SizedBox(height: 10),
            Container(
              decoration: BoxDecoration(
                color: isDark
                    ? AppColors.darkBackground
                    : const Color(0xFFF1F5F9),
                borderRadius: BorderRadius.circular(8),
                border: Border.all(color: borderColor),
              ),
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 2),
              child: Row(
                children: [
                  Expanded(
                    child: TextField(
                      controller: _replyController,
                      autofocus: true,
                      style: TextStyle(
                        fontSize: 12,
                        color: textColor,
                        fontFamily: 'Tajawal',
                      ),
                      decoration: InputDecoration(
                        hintText: context.loc.playerWriteReplyHint,
                        hintStyle: TextStyle(
                          fontSize: 11,
                          color: textSubColor,
                          fontFamily: 'Tajawal',
                        ),
                        border: InputBorder.none,
                        isDense: true,
                        contentPadding: const EdgeInsets.symmetric(vertical: 8),
                      ),
                    ),
                  ),
                  const SizedBox(width: 6),
                  AppButton(
                    text: context.loc.playerSendReplyBtn,
                    width: null,
                    height: 30,
                    fontSize: 11,
                    borderRadius: 6,
                    padding: const EdgeInsets.symmetric(horizontal: 12),
                    onPressed: () => _replyToComment(provider, comment.id),
                  ),
                ],
              ),
            ),
          ],
        ],
      ),
    );
  }

  // ================= 6. TAB 4: COURSE RATINGS & REVIEWS =================
  Widget _buildCourseRatingsTabView(
    CourseLearningProvider provider,
    CourseDetailsModel course,
    Color cardBg,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isDark,
    bool isAr,
  ) {
    return LessonPlayerRatingsTab(
      provider: provider,
      course: course,
      cardBg: cardBg,
      borderColor: borderColor,
      textColor: textColor,
      textSubColor: textSubColor,
      isDark: isDark,
      isAr: isAr,
    );
  }

  // ================= 7. BOTTOM NAVIGATION BAR =================
  Widget _buildBottomPlayerNavBar(
    CourseLearningProvider provider,
    CourseLectureModel? currentLecture,
    bool isCompleted,
    Color cardBg,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isDark,
    bool isAr,
  ) {
    return LessonPlayerBottomNav(
      hasPrev: provider.hasPreviousLesson,
      onPrevious: provider.hasPreviousLesson ? () => _playPreviousLesson(provider) : null,
      onNext: () => _playNextLesson(provider),
      cardBg: cardBg,
      borderColor: borderColor,
      textColor: textColor,
      textSubColor: textSubColor,
      isDark: isDark,
      isAr: isAr,
    );
  }

  Widget _buildSkeletonLoading(Color cardBg, Color borderColor, bool isDark) {
    return const LessonPlayerSkeleton();
  }
}
