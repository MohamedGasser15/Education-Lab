import 'dart:math' as math;
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intl/intl.dart' hide TextDirection;
import 'package:provider/provider.dart';
import 'package:mobile/core/extensions/localization_ext.dart';
import 'package:mobile/core/services/api_client.dart';
import 'package:mobile/core/services/sound_service.dart';
import 'package:mobile/core/services/stripe_service.dart';
import 'package:mobile/core/theme/app_colors.dart';
import 'package:mobile/core/utils/app_responsive.dart';
import 'package:mobile/core/utils/app_snackbar.dart';
import 'package:mobile/core/widgets/app_button.dart';
import 'package:mobile/core/widgets/app_network_image.dart';
import 'package:mobile/features/cart/presentation/providers/cart_provider.dart';
import 'package:mobile/features/cart/presentation/widgets/checkout_card_formatters.dart';
import 'package:mobile/features/cart/presentation/widgets/checkout_confetti_painter.dart';
import 'package:mobile/features/inbox/presentation/providers/notification_provider.dart';
import 'package:mobile/features/learning/presentation/providers/enrollment_provider.dart';
import 'package:mobile/features/profile/data/models/payment_intent_models.dart';
import 'package:mobile/features/profile/data/repositories/payment_repository.dart';

class CheckoutScreen extends StatefulWidget {
  const CheckoutScreen({super.key});

  @override
  State<CheckoutScreen> createState() => _CheckoutScreenState();
}

class _CheckoutScreenState extends State<CheckoutScreen>
    with TickerProviderStateMixin, WidgetsBindingObserver {
  // Stepper State (1: Customer Info, 2: Payment Method, 3: Confirmation, 4: Success)
  int _currentStep = 1;
  int _previousStep = 1;

  // Repositories & Services
  final PaymentRepository _paymentRepo = PaymentRepository();
  final StripeService _stripeService = StripeService();

  // Form Controllers
  final _formKey = GlobalKey<FormState>();
  final TextEditingController _nameController = TextEditingController();
  final TextEditingController _phoneController = TextEditingController();
  final TextEditingController _postalCodeController = TextEditingController();
  bool _saveInfoForNextTime = true;
  bool _isLoadingUserData = false;

  // Payment Form Controllers (Stripe Integration)
  final TextEditingController _cardNumberController = TextEditingController();
  final TextEditingController _expiryController = TextEditingController();
  final TextEditingController _cvcController = TextEditingController();
  final TextEditingController _cardHolderController = TextEditingController();

  bool _isProcessing = false;
  bool _isDisposed = false;
  String? _activePendingCheckoutRef;
  String _orderNumber = '';
  String? _errorMessage;

  // 3D Card Flip Animation & Focus Nodes
  late final AnimationController _flipController;
  late final AnimationController _shimmerController;

  // Success Celebration & Confetti
  late final AnimationController _successAnimController;
  late final Animation<double> _badgeScaleAnimation;
  late final Animation<double> _contentSlideAnimation;
  late final Animation<double> _confettiAnimation;
  late final List<ConfettiParticle> _confettiParticles;

  double _paidAmount = 0.0;
  int _purchasedItemsCount = 0;
  String _paidCardBrand = 'VISA';
  String _paidLastFour = '4242';
  DateTime _purchaseTime = DateTime.now();
  bool _copiedRef = false;

  final FocusNode _cardNumberFocusNode = FocusNode();
  final FocusNode _expiryFocusNode = FocusNode();
  final FocusNode _cvcFocusNode = FocusNode();
  final FocusNode _cardHolderFocusNode = FocusNode();

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _loadUserData();
    _resumePendingCheckoutIfAny();

    _flipController = AnimationController(
      vsync: this,
      duration: const Duration(milliseconds: 550),
    );

    _shimmerController = AnimationController(
      vsync: this,
      duration: const Duration(milliseconds: 3200),
    )..repeat();

    _confettiParticles = _generateConfettiParticles();
    _successAnimController = AnimationController(
      vsync: this,
      duration: const Duration(milliseconds: 2600),
    );
    _badgeScaleAnimation = Tween<double>(begin: 0.0, end: 1.0).animate(
      CurvedAnimation(
        parent: _successAnimController,
        curve: const Interval(0.0, 0.45, curve: Curves.elasticOut),
      ),
    );
    _contentSlideAnimation = Tween<double>(begin: 35.0, end: 0.0).animate(
      CurvedAnimation(
        parent: _successAnimController,
        curve: const Interval(0.25, 0.7, curve: Curves.easeOutCubic),
      ),
    );
    _confettiAnimation = Tween<double>(begin: 0.0, end: 1.0).animate(
      CurvedAnimation(
        parent: _successAnimController,
        curve: const Interval(0.0, 1.0, curve: Curves.easeOutQuad),
      ),
    );

    _cardNumberFocusNode.addListener(_onFocusChanged);
    _expiryFocusNode.addListener(_onFocusChanged);
    _cardHolderFocusNode.addListener(_onFocusChanged);
    _cvcFocusNode.addListener(() {
      if (_cvcFocusNode.hasFocus) {
        _flipController.forward();
      } else {
        _flipController.reverse();
      }
      _onFocusChanged();
    });

    // Rebuild live preview on card changes
    _cardNumberController.addListener(_onCardFieldChanged);
    _expiryController.addListener(_onCardFieldChanged);
    _cardHolderController.addListener(_onCardFieldChanged);
    _cvcController.addListener(_onCardFieldChanged);
  }

  List<ConfettiParticle> _generateConfettiParticles() {
    final rand = math.Random(42);
    final colors = [
      AppColors.emerald,
      AppColors.accent,
      AppColors.gold,
      AppColors.rose,
      AppColors.purple,
      AppColors.sky,
      AppColors.error,
    ];

    return List.generate(55, (i) {
      return ConfettiParticle(
        x: rand.nextDouble(),
        y: -0.2 - rand.nextDouble() * 0.3,
        speed: 0.6 + rand.nextDouble() * 0.8,
        angle: rand.nextDouble() * math.pi * 2,
        rotationSpeed: 2.0 + rand.nextDouble() * 5.0,
        color: colors[rand.nextInt(colors.length)],
        size: 7.0 + rand.nextDouble() * 7.0,
        isCircle: rand.nextBool(),
      );
    });
  }

  void _playSuccessCelebration() async {
    _successAnimController.forward(from: 0.0);
    SoundService().playSuccess();
    HapticFeedback.mediumImpact();
    await Future.delayed(const Duration(milliseconds: 120));
    HapticFeedback.heavyImpact();
    await Future.delayed(const Duration(milliseconds: 160));
    HapticFeedback.mediumImpact();
  }

  void _onFocusChanged() {
    if (mounted) setState(() {});
  }

  void _onCardFieldChanged() {
    if (mounted) {
      setState(() {});
    }
  }

  Future<void> _loadUserData() async {
    setState(() => _isLoadingUserData = true);
    final result = await _paymentRepo.getUserData();
    if (result is Success<PaymentUserDataModel> && mounted) {
      final user = result.data;
      if (_nameController.text.isEmpty && user.fullName.isNotEmpty) {
        _nameController.text = user.fullName;
      }
      if (_phoneController.text.isEmpty &&
          (user.phoneNumber ?? '').isNotEmpty) {
        _phoneController.text = user.phoneNumber!;
      }
      if (_postalCodeController.text.isEmpty &&
          (user.postalCode ?? '').isNotEmpty) {
        _postalCodeController.text = user.postalCode!;
      }
    }
    if (mounted) {
      setState(() => _isLoadingUserData = false);
    }
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed &&
        !_isDisposed &&
        !_isProcessing &&
        _currentStep != 4) {
      _resumePendingCheckoutIfAny();
    }
  }

  Future<void> _resumePendingCheckoutIfAny() async {
    final pendingRef =
        _activePendingCheckoutRef ?? await _stripeService.loadPendingCheckoutRef();
    if (pendingRef == null || pendingRef.isEmpty || _isDisposed || !mounted) {
      return;
    }

    final statusRes = await _paymentRepo.getCheckoutStatus(pendingRef);
    if (_isDisposed || !mounted) return;
    if (statusRes is Success<PaymentResponseModel>) {
      final s = statusRes.data.status?.toLowerCase();
      if (s == 'completed') {
        await _stripeService.clearPendingCheckoutRef();
        _activePendingCheckoutRef = null;
        if (!mounted) return;
        context.read<CartProvider>().fetchCart(forceRefresh: true);
        context.read<EnrollmentProvider>().fetchEnrollments(forceRefresh: true);
        context.read<NotificationProvider>().fetchNotifications(forceRefresh: true);
        setState(() {
          _isProcessing = false;
          _currentStep = 4;
          _paidAmount = statusRes.data.amount;
          _purchasedItemsCount = context.read<CartProvider>().items.length;
          _paidCardBrand = 'Stripe Checkout';
          _paidLastFour = '****';
          _purchaseTime = DateTime.now();
          _orderNumber = 'EDU-${DateTime.now().millisecondsSinceEpoch.toString().substring(4)}';
        });
        _playSuccessCelebration();
      } else if (s == 'failed' || s == 'canceled' || s == 'expired') {
        await _stripeService.clearPendingCheckoutRef();
        _activePendingCheckoutRef = null;
      }
    }
  }

  @override
  void dispose() {
    _isDisposed = true;
    WidgetsBinding.instance.removeObserver(this);
    _cardNumberFocusNode.removeListener(_onFocusChanged);
    _expiryFocusNode.removeListener(_onFocusChanged);
    _cardHolderFocusNode.removeListener(_onFocusChanged);
    _cardNumberFocusNode.dispose();
    _expiryFocusNode.dispose();
    _cardHolderFocusNode.dispose();
    _cvcFocusNode.dispose();
    _flipController.dispose();
    _shimmerController.dispose();
    _successAnimController.dispose();

    _cardNumberController.removeListener(_onCardFieldChanged);
    _expiryController.removeListener(_onCardFieldChanged);
    _cardHolderController.removeListener(_onCardFieldChanged);
    _cvcController.removeListener(_onCardFieldChanged);

    _nameController.dispose();
    _phoneController.dispose();
    _postalCodeController.dispose();
    _cardNumberController.dispose();
    _expiryController.dispose();
    _cvcController.dispose();
    _cardHolderController.dispose();
    super.dispose();
  }

  void _goToStep(int step) {
    if (step > _currentStep && _currentStep == 1) {
      if (!(_formKey.currentState?.validate() ?? true)) {
        HapticFeedback.mediumImpact();
        return;
      }
    }
    HapticFeedback.lightImpact();
    setState(() {
      _previousStep = _currentStep;
      _currentStep = step;
      _errorMessage = null;
    });
  }

  void _processPayment() async {
    if (_isProcessing) return;
    HapticFeedback.mediumImpact();
    final loc = context.loc;
    setState(() {
      _isProcessing = true;
      _errorMessage = null;
    });

    final cartProvider = context.read<CartProvider>();
    final isFree = cartProvider.finalPrice <= 0;
    final courseIds = cartProvider.items.map((i) => i.courseId).toList();

    if (courseIds.isEmpty) {
      setState(() => _isProcessing = false);
      AppSnackbar.showError(context, loc.checkoutCartEmptySnackbar);
      return;
    }

    // 1. Server-authoritative checkout request (server ignores client Amount)
    final request = PaymentRequestModel(
      amount: cartProvider.finalPrice,
      currency: 'usd',
      description: 'Payment for ${cartProvider.items.length} courses',
      courseIds: courseIds,
      fullName: _nameController.text.trim(),
      phoneNumber: _phoneController.text.trim(),
      postalCode: _postalCodeController.text.trim(),
    );

    void handlePaymentFailure(String msg) {
      SoundService().playFailed();
      HapticFeedback.heavyImpact();
      if (!mounted) return;
      setState(() {
        _isProcessing = false;
        _errorMessage = msg;
      });
      AppSnackbar.showError(context, msg);
    }

    String paymentIntentId = '';

    if (!isFree) {
      // Use Stripe-hosted Checkout Session (no raw PAN/CVC transmitted by EduLab)
      final sessionResult = await _paymentRepo.createCheckoutSession(
        courseIds: courseIds,
        currency: 'usd',
      );
      if (sessionResult is! Success<PaymentResponseModel>) {
        final msg = (sessionResult as Failure).message;
        handlePaymentFailure(
          msg.isNotEmpty ? msg : loc.checkoutPaymentStartFailed,
        );
        return;
      }

      final sessionData = sessionResult.data;
      paymentIntentId =
          sessionData.checkoutReferenceId ?? sessionData.paymentIntentId ?? '';
      final checkoutUrl = sessionData.checkoutUrl ?? '';

      if (sessionData.status == 'completed' || sessionData.amount == 0) {
        // Server resolved a legitimately free/100%-discounted checkout
      } else if (checkoutUrl.isEmpty) {
        handlePaymentFailure(loc.checkoutClientSecretMissing);
        return;
      } else {
        _activePendingCheckoutRef = paymentIntentId;
        await _stripeService.savePendingCheckoutRef(paymentIntentId);
        final launchResult = await _stripeService.openHostedCheckout(checkoutUrl);
        if (!launchResult.success) {
          await _stripeService.clearPendingCheckoutRef();
          _activePendingCheckoutRef = null;
          handlePaymentFailure(
            launchResult.errorMessage ?? loc.checkoutStripeProcessingFailed,
          );
          return;
        }

        // Confirm via authoritative backend state (webhook / Checkout Session status)
        final statusResult = await _stripeService.pollAuthoritativeStatus(
          _paymentRepo,
          paymentIntentId,
          isCancelled: () => _isDisposed || !mounted,
        );
        if (statusResult is! Success<PaymentResponseModel> ||
            statusResult.data.status?.toLowerCase() != 'completed') {
          if (statusResult is Success<PaymentResponseModel>) {
            await _stripeService.clearPendingCheckoutRef();
            _activePendingCheckoutRef = null;
          }
          final msg = statusResult is Failure<PaymentResponseModel>
              ? statusResult.message
              : loc.checkoutServerConfirmationFailed;
          handlePaymentFailure(msg);
          return;
        }
        await _stripeService.clearPendingCheckoutRef();
        _activePendingCheckoutRef = null;
      }
    } else {
      final intentResult = await _paymentRepo.createPaymentIntent(request);
      if (intentResult is! Success<PaymentResponseModel>) {
        final msg = (intentResult as Failure).message;
        handlePaymentFailure(
          msg.isNotEmpty ? msg : loc.checkoutPaymentStartFailed,
        );
        return;
      }
      paymentIntentId = intentResult.data.paymentIntentId ?? '';

      final confirmResult = await _paymentRepo.confirmPayment(paymentIntentId);
      if (confirmResult is! Success<PaymentResponseModel>) {
        final msg = (confirmResult as Failure).message;
        handlePaymentFailure(
          msg.isNotEmpty ? msg : loc.checkoutServerConfirmationFailed,
        );
        return;
      }
    }

    final paidAmount = cartProvider.finalPrice;
    final purchasedItemsCount = cartProvider.items.length;
    final paidCardBrand = isFree ? 'Free' : 'Stripe Checkout';
    final paidLastFour = isFree ? '0000' : '****';
    final purchaseTime = DateTime.now();

    // 4. Synchronize with other Providers
    if (!mounted) return;
    context.read<CartProvider>().fetchCart(forceRefresh: true);
    context.read<EnrollmentProvider>().fetchEnrollments(forceRefresh: true);
    context.read<NotificationProvider>().fetchNotifications(forceRefresh: true);

    setState(() {
      _isProcessing = false;
      _currentStep = 4; // Step 4: Success View
      _paidAmount = paidAmount;
      _purchasedItemsCount = purchasedItemsCount;
      _paidCardBrand = paidCardBrand;
      _paidLastFour = paidLastFour;
      _purchaseTime = purchaseTime;
      _copiedRef = false;
      _orderNumber = paymentIntentId.startsWith('free_')
          ? 'FREE-${paymentIntentId.substring(5, 13).toUpperCase()}'
          : 'EDU-${DateTime.now().millisecondsSinceEpoch.toString().substring(4)}';
    });

    _playSuccessCelebration();
  }

  @override
  Widget build(BuildContext context) {
    final isForward = _currentStep >= _previousStep;
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final bgColor = AppColors.getBackground(context);
    final cardBg = AppColors.getSurface(context);
    final inputFill = isDark
        ? AppColors.darkSurfaceMuted
        : AppColors.background;
    final borderColor = AppColors.getBorder(context);
    final textColor = AppColors.getTextPrimary(context);
    final textSubColor = AppColors.getTextSecondary(context);
    final isAr = context.isArabic;

    final cartProvider = context.watch<CartProvider>();
    final cartItems = cartProvider.items;
    final isFree = cartProvider.finalPrice <= 0;

    // Empty Cart Check (only before completing purchase)
    final isCartEmpty =
        cartItems.isEmpty && _currentStep != 4 && !_isProcessing;

    return Scaffold(
      backgroundColor: bgColor,
      appBar: AppBar(
        backgroundColor: cardBg,
        elevation: 0,
        centerTitle: true,
        leading: _currentStep == 4
            ? null
            : IconButton(
                icon: Icon(
                  Directionality.of(context) == TextDirection.rtl
                      ? Icons.arrow_forward_rounded
                      : Icons.arrow_back_rounded,
                  color: textColor,
                ),
                onPressed: () {
                  if (_currentStep > 1) {
                    _goToStep(_currentStep - 1);
                  } else if (Navigator.of(context).canPop()) {
                    Navigator.of(context).pop();
                  } else {
                    Navigator.of(context).pushReplacementNamed('/main');
                  }
                },
              ),
        title: Text(
          _currentStep == 4
              ? context.loc.checkoutSuccessTitle
              : context.loc.checkoutTitle,
          style: TextStyle(
            fontSize: 17,
            fontWeight: FontWeight.w900,
            color: textColor,
            fontFamily: 'Tajawal',
          ),
        ),
      ),
      body: _currentStep == 4
          ? _buildSuccessView(
              cardBg,
              borderColor,
              textColor,
              textSubColor,
              isDark,
            )
          : isCartEmpty
          ? _buildEmptyCartView(
              cardBg,
              borderColor,
              textColor,
              textSubColor,
              isAr,
            )
          : ListView(
              physics: const BouncingScrollPhysics(),
              padding: EdgeInsets.fromLTRB(
                AppResponsive.screenPadding(context),
                14,
                AppResponsive.screenPadding(context),
                40,
              ),
              children: [
                // 1. Stepper Header
                _buildStepperHeader(cardBg, borderColor, isDark),

                const SizedBox(height: 16),

                // 2. Animated Step Switcher
                AnimatedSwitcher(
                  duration: const Duration(milliseconds: 320),
                  switchInCurve: Curves.easeInOutCubic,
                  switchOutCurve: Curves.easeInOutCubic,
                  transitionBuilder: (child, animation) {
                    final offsetBegin = isForward
                        ? const Offset(-0.15, 0.0)
                        : const Offset(0.15, 0.0);
                    return SlideTransition(
                      position: Tween<Offset>(
                        begin: offsetBegin,
                        end: Offset.zero,
                      ).animate(animation),
                      child: FadeTransition(opacity: animation, child: child),
                    );
                  },
                  child: KeyedSubtree(
                    key: ValueKey('step_$_currentStep'),
                    child: _buildCurrentStepWidget(
                      cardBg,
                      inputFill,
                      borderColor,
                      textColor,
                      textSubColor,
                      isDark,
                      isFree,
                      isAr,
                    ),
                  ),
                ),

                const SizedBox(height: 20),

                // 3. Order Summary & Guarantee Card
                _buildOrderSummaryCard(
                  cartProvider,
                  cardBg,
                  borderColor,
                  textColor,
                  textSubColor,
                  isDark,
                  isFree,
                  isAr,
                ),
              ],
            ),
    );
  }

  Widget _buildEmptyCartView(
    Color cardBg,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isAr,
  ) {
    return Center(
      child: Padding(
        padding: const EdgeInsets.all(32),
        child: Column(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            Container(
              width: 80,
              height: 80,
              decoration: BoxDecoration(
                color: AppColors.primary.withValues(alpha: 0.1),
                shape: BoxShape.circle,
              ),
              child: const Icon(
                Icons.shopping_bag_outlined,
                size: 40,
                color: AppColors.primary,
              ),
            ),
            const SizedBox(height: 20),
            Text(
              context.loc.checkoutEmptyCartTitle,
              style: TextStyle(
                fontSize: 18,
                fontWeight: FontWeight.bold,
                color: textColor,
                fontFamily: 'Tajawal',
              ),
            ),
            const SizedBox(height: 8),
            Text(
              context.loc.checkoutEmptyCartDesc,
              textAlign: TextAlign.center,
              style: TextStyle(
                fontSize: 13,
                color: textSubColor,
                fontFamily: 'Tajawal',
                height: 1.4,
              ),
            ),
            const SizedBox(height: 24),
            AppButton(
              width: 200,
              height: 48,
              borderRadius: 12,
              icon: const Icon(
                Icons.explore_outlined,
                size: 18,
                color: Colors.white,
              ),
              label: context.loc.exploreTitle,
              fontSize: 13.5,
              onPressed: () {
                if (Navigator.of(context).canPop()) {
                  Navigator.of(context).pop();
                } else {
                  Navigator.of(context).pushReplacementNamed('/catalog');
                }
              },
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildCurrentStepWidget(
    Color cardBg,
    Color inputFill,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isDark,
    bool isFree,
    bool isAr,
  ) {
    switch (_currentStep) {
      case 1:
        return _buildCustomerInfoStep(
          cardBg,
          inputFill,
          borderColor,
          textColor,
          isFree,
          isAr,
        );
      case 2:
        return _buildPaymentMethodStep(
          cardBg,
          inputFill,
          borderColor,
          textColor,
          isFree,
          isAr,
        );
      case 3:
        return _buildOrderConfirmationStep(
          cardBg,
          inputFill,
          borderColor,
          textColor,
          textSubColor,
          isDark,
          isFree,
          isAr,
        );
      default:
        return const SizedBox.shrink();
    }
  }

  // ================= 1. SMOOTH ANIMATED STEPPER HEADER =================
  Widget _buildStepperHeader(Color cardBg, Color borderColor, bool isDark) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 14),
      decoration: BoxDecoration(
        color: cardBg,
        borderRadius: BorderRadius.circular(16),
        border: Border.all(color: borderColor),
        boxShadow: [
          BoxShadow(
            color: Colors.black.withValues(alpha: 0.02),
            blurRadius: 10,
            offset: const Offset(0, 2),
          ),
        ],
      ),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        children: [
          _buildStepNode(
            1,
            context.loc.checkoutBuyerInfo,
            Icons.person_rounded,
            isDark,
          ),
          _buildStepLine(_currentStep >= 2, isDark),
          _buildStepNode(
            2,
            context.loc.checkoutPaymentMethod,
            Icons.credit_card_rounded,
            isDark,
          ),
          _buildStepLine(_currentStep >= 3, isDark),
          _buildStepNode(
            3,
            context.loc.checkoutReviewConfirm,
            Icons.check_circle_rounded,
            isDark,
          ),
        ],
      ),
    );
  }

  Widget _buildStepNode(int stepNum, String title, IconData icon, bool isDark) {
    final isActive = _currentStep == stepNum;
    final isDone = _currentStep > stepNum;

    return Column(
      children: [
        AnimatedContainer(
          duration: const Duration(milliseconds: 280),
          curve: Curves.easeInOut,
          width: 36,
          height: 36,
          decoration: BoxDecoration(
            shape: BoxShape.circle,
            color: isDone
                ? AppColors.emerald
                : (isActive
                      ? AppColors.primary
                      : (isDark
                            ? AppColors.darkSurfaceMuted
                            : AppColors.surfaceMuted)),
            border: Border.all(
              color: isDone
                  ? AppColors.emerald
                  : (isActive
                        ? AppColors.primary
                        : (isDark ? AppColors.darkBorder : AppColors.border)),
              width: 1.5,
            ),
            boxShadow: isActive
                ? [
                    BoxShadow(
                      color: AppColors.primary.withValues(alpha: 0.35),
                      blurRadius: 10,
                      offset: const Offset(0, 3),
                    ),
                  ]
                : null,
          ),
          child: Center(
            child: Icon(
              isDone ? Icons.check_rounded : icon,
              size: 16,
              color: isDone || isActive
                  ? Colors.white
                  : (isDark ? Colors.white60 : AppColors.textSecondary),
            ),
          ),
        ),
        const SizedBox(height: 6),
        Text(
          title,
          style: TextStyle(
            fontSize: 10.5,
            fontWeight: isActive || isDone
                ? FontWeight.bold
                : FontWeight.normal,
            color: isActive
                ? AppColors.primary
                : (isDone
                      ? AppColors.emerald
                      : (isDark ? Colors.white60 : AppColors.textSecondary)),
            fontFamily: 'Tajawal',
          ),
        ),
      ],
    );
  }

  Widget _buildStepLine(bool isPassed, bool isDark) {
    return Expanded(
      child: Padding(
        padding: const EdgeInsets.only(bottom: 18, left: 6, right: 6),
        child: AnimatedContainer(
          duration: const Duration(milliseconds: 280),
          height: 2,
          decoration: BoxDecoration(
            color: isPassed
                ? AppColors.emerald
                : (isDark ? AppColors.darkBorder : AppColors.border),
            borderRadius: BorderRadius.circular(2),
          ),
        ),
      ),
    );
  }

  // ================= 2. STEP 1: CUSTOMER INFO =================
  Widget _buildCustomerInfoStep(
    Color cardBg,
    Color inputFill,
    Color borderColor,
    Color textColor,
    bool isFree,
    bool isAr,
  ) {
    return Container(
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: cardBg,
        borderRadius: BorderRadius.circular(16),
        border: Border.all(color: borderColor),
      ),
      child: Form(
        key: _formKey,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                const Icon(
                  Icons.person_outline_rounded,
                  color: AppColors.primary,
                  size: 20,
                ),
                const SizedBox(width: 6),
                Text(
                  context.loc.checkoutPersonalInfoTitle,
                  style: TextStyle(
                    fontSize: 14,
                    fontWeight: FontWeight.bold,
                    color: textColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
                if (_isLoadingUserData) ...[
                  const Spacer(),
                  const SizedBox(
                    width: 14,
                    height: 14,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  ),
                ],
              ],
            ),
            const SizedBox(height: 14),

            // Full Name Input
            _buildInputField(
              controller: _nameController,
              label: context.loc.checkoutFullNameLabel,
              hint: context.loc.checkoutFullNameHint,
              icon: Icons.person_rounded,
              inputFill: inputFill,
              borderColor: borderColor,
              textColor: textColor,
              validator: (v) => (v == null || v.trim().length < 3)
                  ? context.loc.checkoutFullNameRequired
                  : null,
            ),
            const SizedBox(height: 12),

            // Phone Number Input
            _buildInputField(
              controller: _phoneController,
              label: context.loc.checkoutPhoneLabel,
              hint: '+966 50 123 4567',
              icon: Icons.phone_rounded,
              keyboardType: TextInputType.phone,
              inputFill: inputFill,
              borderColor: borderColor,
              textColor: textColor,
              validator: (v) => (v == null || v.trim().length < 8)
                  ? context.loc.checkoutPhoneRequired
                  : null,
            ),
            const SizedBox(height: 12),

            // Postal Code Input
            _buildInputField(
              controller: _postalCodeController,
              label: context.loc.checkoutPostalLabel,
              hint: '11564',
              icon: Icons.location_on_rounded,
              keyboardType: TextInputType.number,
              inputFill: inputFill,
              borderColor: borderColor,
              textColor: textColor,
              validator: (v) => (v == null || v.trim().isEmpty)
                  ? context.loc.checkoutPostalRequired
                  : null,
            ),
            const SizedBox(height: 14),

            // Save info checkbox
            GestureDetector(
              onTap: () {
                HapticFeedback.selectionClick();
                setState(() => _saveInfoForNextTime = !_saveInfoForNextTime);
              },
              child: AnimatedContainer(
                duration: const Duration(milliseconds: 200),
                padding: const EdgeInsets.all(10),
                decoration: BoxDecoration(
                  color: _saveInfoForNextTime
                      ? AppColors.primaryLight
                      : inputFill,
                  borderRadius: BorderRadius.circular(10),
                  border: Border.all(
                    color: _saveInfoForNextTime
                        ? AppColors.roleInstructorBorder
                        : borderColor,
                  ),
                ),
                child: Row(
                  children: [
                    Icon(
                      _saveInfoForNextTime
                          ? Icons.check_box_rounded
                          : Icons.check_box_outline_blank_rounded,
                      color: _saveInfoForNextTime
                          ? AppColors.primary
                          : AppColors.textMuted,
                      size: 19,
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        context.loc.checkoutSaveInfo,
                        style: TextStyle(
                          fontSize: 11.5,
                          fontWeight: FontWeight.w600,
                          color: _saveInfoForNextTime
                              ? AppColors.primaryDark
                              : textColor,
                          fontFamily: 'Tajawal',
                        ),
                      ),
                    ),
                  ],
                ),
              ),
            ),
            const SizedBox(height: 20),

            // Continue Button (If Free -> jumps to confirmation directly like MVC)
            AppButton(
              height: 50,
              borderRadius: 12,
              label: isFree
                  ? context.loc.checkoutContinueFreeReview
                  : context.loc.checkoutContinueToPayment,
              fontSize: 13.5,
              icon: Icon(
                Directionality.of(context) == TextDirection.rtl
                    ? Icons.arrow_back_rounded
                    : Icons.arrow_forward_rounded,
                size: 16,
                color: Colors.white,
              ),
              onPressed: () {
                if (!_formKey.currentState!.validate()) return;
                if (isFree) {
                  _goToStep(3);
                } else {
                  _goToStep(2);
                }
              },
            ),
          ],
        ),
      ),
    );
  }

  // ================= 3. STEP 2: PAYMENT METHOD & LIVE CARD PREVIEW =================
  Widget _buildPaymentMethodStep(
    Color cardBg,
    Color inputFill,
    Color borderColor,
    Color textColor,
    bool isFree,
    bool isAr,
  ) {
    return Container(
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: cardBg,
        borderRadius: BorderRadius.circular(16),
        border: Border.all(color: borderColor),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              const Icon(
                Icons.credit_card_rounded,
                color: AppColors.primary,
                size: 20,
              ),
              const SizedBox(width: 6),
              Text(
                context.loc.checkoutSelectPayment,
                style: TextStyle(
                  fontSize: 14,
                  fontWeight: FontWeight.bold,
                  color: textColor,
                  fontFamily: 'Tajawal',
                ),
              ),
            ],
          ),
          const SizedBox(height: 14),

          // Free Order Note
          if (isFree) ...[
            Container(
              padding: const EdgeInsets.all(16),
              decoration: BoxDecoration(
                color: AppColors.emeraldLight,
                borderRadius: BorderRadius.circular(14),
                border: Border.all(
                  color: AppColors.emerald.withValues(alpha: 0.3),
                ),
              ),
              child: Row(
                children: [
                  const Icon(
                    Icons.card_giftcard_rounded,
                    color: AppColors.emerald,
                    size: 28,
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          context.loc.checkoutFreeOrderBadge,
                          style: const TextStyle(
                            fontWeight: FontWeight.bold,
                            fontSize: 13,
                            color: AppColors.successDark,
                            fontFamily: 'Tajawal',
                          ),
                        ),
                        const SizedBox(height: 2),
                        Text(
                          context.loc.checkoutFreeOrderNotice,
                          style: const TextStyle(
                            fontSize: 11.5,
                            color: AppColors.emerald,
                            fontFamily: 'Tajawal',
                            height: 1.3,
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
            ),
          ] else ...[
            // Stripe Payment Gateway Header & Badge
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
              decoration: BoxDecoration(
                color: const Color(0xFF635BFF).withValues(alpha: 0.08),
                borderRadius: BorderRadius.circular(12),
                border: Border.all(
                  color: const Color(0xFF635BFF).withValues(alpha: 0.25),
                ),
              ),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  Expanded(
                    child: Row(
                      children: [
                        const Icon(
                          Icons.lock_rounded,
                          color: Color(0xFF635BFF),
                          size: 18,
                        ),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            context.loc.checkoutSecureSSL,
                            style: const TextStyle(
                              fontSize: 11.5,
                              fontWeight: FontWeight.bold,
                              color: Color(0xFF4338CA),
                              fontFamily: 'Tajawal',
                            ),
                            maxLines: 2,
                            overflow: TextOverflow.ellipsis,
                          ),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(width: 8),
                  Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 3,
                    ),
                    decoration: BoxDecoration(
                      color: const Color(0xFF635BFF),
                      borderRadius: BorderRadius.circular(6),
                    ),
                    child: const Text(
                      'stripe',
                      style: TextStyle(
                        color: Colors.white,
                        fontSize: 12,
                        fontWeight: FontWeight.w900,
                        fontFamily: 'Inter',
                        letterSpacing: -0.5,
                      ),
                    ),
                  ),
                ],
              ),
            ),
            const SizedBox(height: 14),
          ],

          const SizedBox(height: 18),

          // Actions
          Row(
            children: [
              Expanded(
                child: AppButton(
                  height: 48,
                  borderRadius: 10,
                  outlined: true,
                  label: context.loc.registerBack,
                  fontSize: 13,
                  onPressed: () => _goToStep(1),
                ),
              ),
              const SizedBox(width: 10),
              Expanded(
                child: AppButton(
                  height: 48,
                  borderRadius: 10,
                  label: context.loc.checkoutContinueToReview,
                  fontSize: 13,
                  onPressed: () {
                    _goToStep(3);
                  },
                ),
              ),
            ],
          ),
        ],
      ),
    );
  }
  // ================= 4. STEP 3: ORDER CONFIRMATION =================
  Widget _buildOrderConfirmationStep(
    Color cardBg,
    Color inputFill,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isDark,
    bool isFree,
    bool isAr,
  ) {
    final cartProvider = context.watch<CartProvider>();
    final finalPrice = cartProvider.finalPrice;

    final cardNumber = _cardNumberController.text.replaceAll(' ', '');
    final lastFour = cardNumber.length >= 4
        ? cardNumber.substring(cardNumber.length - 4)
        : '4242';

    return Container(
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: cardBg,
        borderRadius: BorderRadius.circular(16),
        border: Border.all(color: borderColor),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              const Icon(
                Icons.assignment_turned_in_rounded,
                color: AppColors.primary,
                size: 20,
              ),
              const SizedBox(width: 6),
              Text(
                context.loc.checkoutReviewConfirm,
                style: TextStyle(
                  fontSize: 14,
                  fontWeight: FontWeight.bold,
                  color: textColor,
                  fontFamily: 'Tajawal',
                ),
              ),
            ],
          ),
          const SizedBox(height: 14),

          // User Info Box
          Container(
            padding: const EdgeInsets.all(12),
            decoration: BoxDecoration(
              color: inputFill,
              borderRadius: BorderRadius.circular(12),
              border: Border.all(color: borderColor),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  mainAxisAlignment: MainAxisAlignment.spaceBetween,
                  children: [
                    Text(
                      context.loc.checkoutBuyerInfo,
                      style: TextStyle(
                        fontSize: 12,
                        fontWeight: FontWeight.bold,
                        fontFamily: 'Tajawal',
                        color: textColor,
                      ),
                    ),
                    GestureDetector(
                      onTap: () => _goToStep(1),
                      child: Text(
                        context.loc.generalEdit,
                        style: const TextStyle(
                          color: AppColors.primary,
                          fontSize: 11,
                          fontWeight: FontWeight.bold,
                          fontFamily: 'Tajawal',
                        ),
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 6),
                Text(
                  '${context.loc.registerFullNameLabel}: ${_nameController.text}',
                  style: TextStyle(
                    fontSize: 11.5,
                    color: textSubColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
                Text(
                  '${context.loc.checkoutPhoneLabel}: ${_phoneController.text}',
                  style: TextStyle(
                    fontSize: 11.5,
                    color: textSubColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
                Text(
                  '${context.loc.checkoutPostalLabel}: ${_postalCodeController.text}',
                  style: TextStyle(
                    fontSize: 11.5,
                    color: textSubColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
              ],
            ),
          ),

          const SizedBox(height: 10),

          // Payment Info Box
          Container(
            padding: const EdgeInsets.all(12),
            decoration: BoxDecoration(
              color: inputFill,
              borderRadius: BorderRadius.circular(12),
              border: Border.all(color: borderColor),
            ),
            child: Row(
              mainAxisAlignment: MainAxisAlignment.spaceBetween,
              children: [
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        context.loc.checkoutPaymentMethod,
                        style: TextStyle(
                          fontSize: 12,
                          fontWeight: FontWeight.bold,
                          fontFamily: 'Tajawal',
                          color: textColor,
                        ),
                      ),
                      const SizedBox(height: 4),
                      Text(
                        isFree
                            ? context.loc.checkoutFreeCheckoutTitle
                            : '${context.loc.checkoutCreditCard} (•••• $lastFour)',
                        style: TextStyle(
                          fontSize: 11.5,
                          color: isFree
                              ? const Color(0xFF059669)
                              : textSubColor,
                          fontWeight: isFree
                              ? FontWeight.bold
                              : FontWeight.normal,
                          fontFamily: 'Tajawal',
                        ),
                      ),
                    ],
                  ),
                ),
                if (!isFree)
                  GestureDetector(
                    onTap: () => _goToStep(2),
                    child: Text(
                      context.loc.generalEdit,
                      style: const TextStyle(
                        color: AppColors.primary,
                        fontSize: 11,
                        fontWeight: FontWeight.bold,
                        fontFamily: 'Tajawal',
                      ),
                    ),
                  ),
              ],
            ),
          ),

          if (_errorMessage != null) ...[
            const SizedBox(height: 12),
            Container(
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(
                color: const Color(0xFFFEE2E2),
                borderRadius: BorderRadius.circular(8),
                border: Border.all(color: const Color(0xFFFCA5A5)),
              ),
              child: Row(
                children: [
                  const Icon(
                    Icons.error_outline_rounded,
                    color: Color(0xFFDC2626),
                    size: 18,
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      _errorMessage!,
                      style: const TextStyle(
                        color: Color(0xFFB91C1C),
                        fontSize: 11.5,
                        fontFamily: 'Tajawal',
                      ),
                    ),
                  ),
                ],
              ),
            ),
          ],

          const SizedBox(height: 18),

          // Pay Button with Loading state
          AppButton(
            height: 52,
            borderRadius: 14,
            backgroundColor: isFree ? const Color(0xFF059669) : null,
            isLoading: _isProcessing,
            icon: Icon(
              isFree ? Icons.card_giftcard_rounded : Icons.lock_rounded,
              size: 18,
              color: Colors.white,
            ),
            label: isFree
                ? context.loc.checkoutConfirmFreeEnrollment
                : '${context.loc.checkoutPayNow} (${context.formatPrice(finalPrice)})',
            fontSize: 14,
            onPressed: _processPayment,
          ),
        ],
      ),
    );
  }

  // ================= 5. SUCCESS VIEW =================
  Widget _buildSuccessView(
    Color cardBg,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isDark,
  ) {
    return Stack(
      children: [
        // Confetti Celebration Particles Layer
        Positioned.fill(
          child: IgnorePointer(
            child: AnimatedBuilder(
              animation: _confettiAnimation,
              builder: (context, _) {
                return CustomPaint(
                  painter: CheckoutConfettiPainter(
                    particles: _confettiParticles,
                    progress: _confettiAnimation.value,
                  ),
                );
              },
            ),
          ),
        ),

        // Main Success Content
        Center(
          child: SingleChildScrollView(
            physics: const BouncingScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 16, 20, 36),
            child: Column(
              mainAxisAlignment: MainAxisAlignment.center,
              children: [
                // Glowing Animated Spring Checkmark Badge
                _buildCelebrationBadge(isDark),
                const SizedBox(height: 24),

                // Animated Body Content (Title, Subtitle, Receipt Card, Action Buttons)
                AnimatedBuilder(
                  animation: _contentSlideAnimation,
                  builder: (context, child) {
                    final offset = _contentSlideAnimation.value;
                    final opacity = (1.0 - (offset / 35.0)).clamp(0.0, 1.0);
                    return Transform.translate(
                      offset: Offset(0, offset),
                      child: Opacity(opacity: opacity, child: child),
                    );
                  },
                  child: Column(
                    children: [
                      // Success Title
                      Text(
                        context.loc.checkoutSuccessTitle,
                        style: TextStyle(
                          fontSize: 22,
                          fontWeight: FontWeight.w900,
                          color: textColor,
                          fontFamily: 'Tajawal',
                          letterSpacing: -0.3,
                        ),
                        textAlign: TextAlign.center,
                      ),
                      const SizedBox(height: 8),

                      // Subtitle
                      Padding(
                        padding: const EdgeInsets.symmetric(horizontal: 16),
                        child: Text(
                          context.loc.checkoutSuccessSubtitle,
                          style: TextStyle(
                            fontSize: 13.5,
                            color: textSubColor,
                            fontFamily: 'Tajawal',
                            height: 1.45,
                          ),
                          textAlign: TextAlign.center,
                        ),
                      ),
                      const SizedBox(height: 24),

                      // Digital Receipt Card
                      _buildDigitalReceiptCard(
                        cardBg,
                        borderColor,
                        textColor,
                        textSubColor,
                        isDark,
                      ),
                      const SizedBox(height: 28),

                      // Action Buttons
                      _buildSuccessActionButtons(textColor, borderColor),
                    ],
                  ),
                ),
              ],
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildCelebrationBadge(bool isDark) {
    return GestureDetector(
      onTap: _playSuccessCelebration,
      child: ScaleTransition(
        scale: _badgeScaleAnimation,
        child: Stack(
          alignment: Alignment.center,
          children: [
            // Outer Soft Glow Ring
            Container(
              width: 120,
              height: 120,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                color: const Color(
                  0xFF10B981,
                ).withValues(alpha: isDark ? 0.15 : 0.12),
              ),
            ),
            // Middle Ripple Ring
            Container(
              width: 98,
              height: 98,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                color: const Color(
                  0xFF10B981,
                ).withValues(alpha: isDark ? 0.28 : 0.22),
              ),
            ),
            // Inner Solid Gradient Badge
            Container(
              width: 78,
              height: 78,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                gradient: const LinearGradient(
                  colors: [Color(0xFF34D399), Color(0xFF059669)],
                  begin: Alignment.topLeft,
                  end: Alignment.bottomRight,
                ),
                boxShadow: [
                  BoxShadow(
                    color: const Color(0xFF059669).withValues(alpha: 0.4),
                    blurRadius: 20,
                    offset: const Offset(0, 8),
                    spreadRadius: 2,
                  ),
                ],
              ),
              child: const Center(
                child: Icon(Icons.check_rounded, color: Colors.white, size: 46),
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildDigitalReceiptCard(
    Color cardBg,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isDark,
  ) {
    final isFree = _paidAmount <= 0;
    final dateStr = DateFormat('dd MMM yyyy, hh:mm a').format(_purchaseTime);

    return Container(
      width: double.infinity,
      decoration: BoxDecoration(
        color: cardBg,
        borderRadius: BorderRadius.circular(18),
        border: Border.all(color: borderColor, width: 1.2),
        boxShadow: [
          BoxShadow(
            color: Colors.black.withValues(alpha: isDark ? 0.25 : 0.04),
            blurRadius: 16,
            offset: const Offset(0, 6),
          ),
        ],
      ),
      child: Column(
        children: [
          // Receipt Top Bar
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 14),
            decoration: BoxDecoration(
              color: isDark
                  ? AppColors.darkSurfaceMuted
                  : const Color(0xFFF8FAFC),
              borderRadius: const BorderRadius.only(
                topLeft: Radius.circular(18),
                topRight: Radius.circular(18),
              ),
            ),
            child: Row(
              mainAxisAlignment: MainAxisAlignment.spaceBetween,
              children: [
                Row(
                  children: [
                    const Icon(
                      Icons.receipt_long_rounded,
                      size: 18,
                      color: AppColors.primary,
                    ),
                    const SizedBox(width: 8),
                    Text(
                      context.loc.checkoutDigitalReceipt,
                      style: TextStyle(
                        fontSize: 13,
                        fontWeight: FontWeight.w800,
                        color: textColor,
                        fontFamily: 'Tajawal',
                      ),
                    ),
                  ],
                ),
                // Order Reference Pill with Copy Action
                InkWell(
                  onTap: () {
                    Clipboard.setData(ClipboardData(text: _orderNumber));
                    HapticFeedback.lightImpact();
                    setState(() => _copiedRef = true);
                    Future.delayed(const Duration(seconds: 2), () {
                      if (mounted) setState(() => _copiedRef = false);
                    });
                  },
                  borderRadius: BorderRadius.circular(8),
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 4,
                    ),
                    decoration: BoxDecoration(
                      color: _copiedRef
                          ? const Color(0xFFECFDF5)
                          : (isDark ? AppColors.darkCard : Colors.white),
                      borderRadius: BorderRadius.circular(8),
                      border: Border.all(
                        color: _copiedRef
                            ? const Color(0xFF10B981)
                            : borderColor,
                      ),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Text(
                          '#$_orderNumber',
                          style: TextStyle(
                            fontSize: 11,
                            fontWeight: FontWeight.w800,
                            fontFamily: 'Inter',
                            color: _copiedRef
                                ? const Color(0xFF059669)
                                : textColor,
                          ),
                        ),
                        const SizedBox(width: 5),
                        Icon(
                          _copiedRef ? Icons.check_rounded : Icons.copy_rounded,
                          size: 13,
                          color: _copiedRef
                              ? const Color(0xFF059669)
                              : textSubColor,
                        ),
                      ],
                    ),
                  ),
                ),
              ],
            ),
          ),

          Padding(
            padding: const EdgeInsets.all(16),
            child: Column(
              children: [
                // 1. Transaction Date
                _buildReceiptRow(
                  icon: Icons.calendar_today_rounded,
                  label: context.loc.checkoutTransactionDate,
                  value: dateStr,
                  textColor: textColor,
                  textSubColor: textSubColor,
                ),
                const SizedBox(height: 12),

                // 2. Payment Method
                _buildReceiptRow(
                  icon: isFree
                      ? Icons.card_giftcard_rounded
                      : Icons.credit_card_rounded,
                  label: context.loc.checkoutPaymentMethod,
                  value: isFree
                      ? context.loc.checkoutFreeEnrollment
                      : '$_paidCardBrand •••• $_paidLastFour',
                  textColor: textColor,
                  textSubColor: textSubColor,
                ),
                const SizedBox(height: 12),

                // 3. Purchased Items Count
                _buildReceiptRow(
                  icon: Icons.school_rounded,
                  label: context.loc.checkoutEnrolledCourses,
                  value: context.loc.checkoutCoursesCount(
                    _purchasedItemsCount.toString(),
                  ),
                  textColor: textColor,
                  textSubColor: textSubColor,
                ),
                const SizedBox(height: 12),

                // 4. Status
                _buildReceiptRow(
                  icon: Icons.verified_rounded,
                  label: context.loc.checkoutTransactionStatus,
                  customValueWidget: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 3,
                    ),
                    decoration: BoxDecoration(
                      color: const Color(0xFFECFDF5),
                      borderRadius: BorderRadius.circular(6),
                      border: Border.all(color: const Color(0xFFA7F3D0)),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        const Icon(
                          Icons.check_circle_rounded,
                          size: 12,
                          color: Color(0xFF059669),
                        ),
                        const SizedBox(width: 4),
                        Text(
                          context.loc.checkoutStatusSuccess,
                          style: const TextStyle(
                            fontSize: 11,
                            fontWeight: FontWeight.w800,
                            color: Color(0xFF059669),
                            fontFamily: 'Tajawal',
                          ),
                        ),
                      ],
                    ),
                  ),
                  textColor: textColor,
                  textSubColor: textSubColor,
                ),

                const Padding(
                  padding: EdgeInsets.symmetric(vertical: 14),
                  child: Divider(height: 1),
                ),

                // 5. Total Paid Amount
                Row(
                  mainAxisAlignment: MainAxisAlignment.spaceBetween,
                  children: [
                    Text(
                      context.loc.checkoutTotalPaid,
                      style: TextStyle(
                        fontSize: 14,
                        fontWeight: FontWeight.w800,
                        color: textColor,
                        fontFamily: 'Tajawal',
                      ),
                    ),
                    Text(
                      isFree
                          ? context.loc.checkoutFreePrice
                          : '\$${_paidAmount.toStringAsFixed(2)}',
                      style: const TextStyle(
                        fontSize: 18,
                        fontWeight: FontWeight.w900,
                        color: Color(0xFF059669),
                        fontFamily: 'Tajawal',
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildReceiptRow({
    required IconData icon,
    required String label,
    String? value,
    Widget? customValueWidget,
    required Color textColor,
    required Color textSubColor,
  }) {
    return Row(
      mainAxisAlignment: MainAxisAlignment.spaceBetween,
      children: [
        Row(
          children: [
            Icon(icon, size: 15, color: textSubColor),
            const SizedBox(width: 8),
            Text(
              label,
              style: TextStyle(
                fontSize: 12.5,
                color: textSubColor,
                fontFamily: 'Tajawal',
                fontWeight: FontWeight.w600,
              ),
            ),
          ],
        ),
        if (customValueWidget != null)
          customValueWidget
        else
          Text(
            value ?? '',
            style: TextStyle(
              fontSize: 12.5,
              fontWeight: FontWeight.w700,
              color: textColor,
              fontFamily: 'Tajawal',
            ),
          ),
      ],
    );
  }

  Widget _buildSuccessActionButtons(Color textColor, Color borderColor) {
    return Column(
      children: [
        // Primary Button: Go to Learning
        AppButton(
          height: 52,
          borderRadius: 14,
          icon: const Icon(
            Icons.play_circle_filled_rounded,
            size: 20,
            color: Colors.white,
          ),
          label: context.loc.checkoutStartLearning,
          fontSize: 14,
          onPressed: () {
            Navigator.pushReplacementNamed(context, '/learning');
          },
        ),
        const SizedBox(height: 10),

        // Secondary Button: Back to Home
        AppButton(
          height: 50,
          borderRadius: 14,
          outlined: true,
          icon: Icon(Icons.home_rounded, size: 18, color: textColor),
          label: context.loc.checkoutBackHome,
          fontSize: 13.5,
          onPressed: () {
            Navigator.pushReplacementNamed(context, '/main');
          },
        ),
      ],
    );
  }

  // ================= 6. LIVE ORDER SUMMARY CARD =================
  Widget _buildOrderSummaryCard(
    CartProvider cartProvider,
    Color cardBg,
    Color borderColor,
    Color textColor,
    Color textSubColor,
    bool isDark,
    bool isFree,
    bool isAr,
  ) {
    final cartItems = cartProvider.items;
    final subtotal = cartProvider.subtotal;
    final discount = cartProvider.discountAmount;
    final finalPrice = cartProvider.finalPrice;

    return Container(
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: cardBg,
        borderRadius: BorderRadius.circular(16),
        border: Border.all(color: borderColor),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            mainAxisAlignment: MainAxisAlignment.spaceBetween,
            children: [
              Text(
                context.loc.cartOrderSummary,
                style: TextStyle(
                  fontSize: 14,
                  fontWeight: FontWeight.bold,
                  color: textColor,
                  fontFamily: 'Tajawal',
                ),
              ),
              Text(
                context.loc.checkoutCoursesCount(cartItems.length.toString()),
                style: TextStyle(
                  fontSize: 11,
                  color: textSubColor,
                  fontFamily: 'Tajawal',
                ),
              ),
            ],
          ),
          const SizedBox(height: 12),

          // Real Course items from CartProvider
          for (final item in cartItems) ...[
            Padding(
              padding: const EdgeInsets.only(bottom: 10),
              child: Row(
                children: [
                  AppNetworkImage(
                    url: item.thumbnailUrl,
                    width: 48,
                    height: 38,
                    fit: BoxFit.cover,
                    borderRadius: BorderRadius.circular(8),
                    placeholder: Container(
                      width: 48,
                      height: 38,
                      color: isDark
                          ? AppColors.darkSurfaceMuted
                          : const Color(0xFFF1F5F9),
                      child: const Icon(
                        Icons.school_rounded,
                        size: 18,
                        color: AppColors.textMuted,
                      ),
                    ),
                    errorWidget: Container(
                      width: 48,
                      height: 38,
                      color: isDark
                          ? AppColors.darkSurfaceMuted
                          : const Color(0xFFF1F5F9),
                      child: const Icon(
                        Icons.school_rounded,
                        size: 18,
                        color: AppColors.textMuted,
                      ),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          item.courseTitle,
                          style: TextStyle(
                            fontSize: 11.5,
                            fontWeight: FontWeight.bold,
                            color: textColor,
                            fontFamily: 'Tajawal',
                          ),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                        if (item.instructorName.isNotEmpty)
                          Text(
                            item.instructorName,
                            style: TextStyle(
                              fontSize: 10,
                              color: textSubColor,
                              fontFamily: 'Tajawal',
                            ),
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                          ),
                      ],
                    ),
                  ),
                  const SizedBox(width: 8),
                  Text(
                    item.totalPrice <= 0
                        ? context.loc.checkoutFreePrice
                        : context.formatPrice(item.totalPrice),
                    style: TextStyle(
                      fontSize: 12.5,
                      fontWeight: FontWeight.bold,
                      fontFamily: 'Tajawal',
                      color: item.totalPrice <= 0
                          ? const Color(0xFF059669)
                          : textColor,
                    ),
                  ),
                ],
              ),
            ),
          ],

          Divider(
            height: 1,
            color: isDark ? AppColors.darkDivider : const Color(0xFFF1F5F9),
          ),
          const SizedBox(height: 10),

          // Price Calculation Rows
          _buildPriceRow(
            context.loc.cartSubtotal,
            context.formatPrice(subtotal),
            textColor: textColor,
            textSubColor: textSubColor,
          ),
          if (discount > 0)
            _buildPriceRow(
              cartProvider.appliedCoupon != null
                  ? '${context.loc.cartCouponDiscount} (${cartProvider.appliedCoupon})'
                  : context.loc.cartCouponDiscount,
              '-${context.formatPrice(discount)}',
              isDiscount: true,
              textColor: textColor,
              textSubColor: textSubColor,
            ),

          const SizedBox(height: 6),
          Divider(
            height: 1,
            color: isDark ? AppColors.darkDivider : const Color(0xFFF1F5F9),
          ),
          const SizedBox(height: 8),

          _buildPriceRow(
            context.loc.cartFinalTotal,
            isFree
                ? context.loc.checkoutFreeZero
                : context.formatPrice(finalPrice),
            isTotal: true,
            textColor: textColor,
            textSubColor: textSubColor,
          ),
          if (!isFree && context.currency.code != 'USD') ...[
            const SizedBox(height: 4),
            Row(
              mainAxisAlignment: MainAxisAlignment.end,
              children: [
                Text(
                  '(${context.loc.usdEquivalentNotice}: ≈ \$${finalPrice.toStringAsFixed(2)} USD)',
                  style: TextStyle(
                    fontSize: 11,
                    fontWeight: FontWeight.w600,
                    color: textSubColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
              ],
            ),
          ],
        ],
      ),
    );
  }

  Widget _buildPriceRow(
    String label,
    String value, {
    bool isDiscount = false,
    bool isTotal = false,
    required Color textColor,
    required Color textSubColor,
  }) {
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 3),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        children: [
          Text(
            label,
            style: TextStyle(
              fontSize: isTotal ? 13.5 : 11.5,
              fontWeight: isTotal ? FontWeight.bold : FontWeight.w500,
              color: isTotal ? textColor : textSubColor,
              fontFamily: 'Tajawal',
            ),
          ),
          Text(
            value,
            style: TextStyle(
              fontSize: isTotal ? 16 : 12,
              fontWeight: isTotal ? FontWeight.w900 : FontWeight.bold,
              color: isTotal
                  ? (value.contains('Free') ||
                            value.contains(context.loc.checkoutFreePrice)
                        ? const Color(0xFF059669)
                        : AppColors.primary)
                  : (isDiscount ? const Color(0xFF059669) : textColor),
              fontFamily: 'Inter',
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildInputField({
    required TextEditingController controller,
    required String label,
    required String hint,
    required IconData icon,
    required Color inputFill,
    required Color borderColor,
    required Color textColor,
    FocusNode? focusNode,
    TextInputType keyboardType = TextInputType.text,
    List<TextInputFormatter>? inputFormatters,
    String? Function(String?)? validator,
    String? Function(String?)? liveValidator,
    void Function(String)? onChanged,
    bool englishOnly = true,
  }) {
    final formatters = <TextInputFormatter>[
      ArabicDigitsToEnglishFormatter(),
      if (englishOnly)
        FilteringTextInputFormatter.deny(RegExp(r'[\u0600-\u06FF]')),
      if (inputFormatters != null) ...inputFormatters,
    ];

    return FormField<String>(
      validator: validator,
      initialValue: controller.text,
      builder: (FormFieldState<String> field) {
        final hasError = field.hasError;

        return Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              mainAxisAlignment: MainAxisAlignment.spaceBetween,
              children: [
                Text(
                  label,
                  style: TextStyle(
                    fontSize: 11.5,
                    fontWeight: FontWeight.bold,
                    color: hasError ? AppColors.error : textColor,
                    fontFamily: 'Tajawal',
                  ),
                ),
                if (hasError && field.errorText != null)
                  Flexible(
                    child: Text(
                      field.errorText!,
                      style: const TextStyle(
                        fontSize: 10.5,
                        fontWeight: FontWeight.w600,
                        color: AppColors.error,
                        fontFamily: 'Tajawal',
                      ),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
              ],
            ),
            const SizedBox(height: 4),
            Directionality(
              textDirection: TextDirection.ltr,
              child: TextField(
                controller: controller,
                focusNode: focusNode,
                keyboardType: keyboardType,
                inputFormatters: formatters,
                onTap: () {
                  if (field.hasError && liveValidator == null) {
                    field.reset();
                  }
                },
                onChanged: (val) {
                  field.didChange(val);
                  onChanged?.call(val);
                  if (liveValidator != null) {
                    final liveErr = liveValidator(val);
                    if (liveErr != null) {
                      field.validate();
                    } else if (field.hasError) {
                      field.reset();
                    }
                  } else {
                    if (field.hasError) {
                      field.reset();
                    }
                  }
                },
                textDirection: TextDirection.ltr,
                textAlign: TextAlign.left,
                style: TextStyle(
                  fontSize: 12.5,
                  fontFamily: 'Inter',
                  color: textColor,
                  fontWeight: FontWeight.w600,
                ),
                decoration: InputDecoration(
                  filled: true,
                  fillColor: inputFill,
                  hintText: hint,
                  hintTextDirection: TextDirection.ltr,
                  hintStyle: const TextStyle(
                    fontSize: 11.5,
                    color: AppColors.textMuted,
                    fontFamily: 'Inter',
                  ),
                  prefixIcon: Icon(
                    icon,
                    size: 18,
                    color: hasError ? AppColors.error : AppColors.textSecondary,
                  ),
                  contentPadding: const EdgeInsets.symmetric(
                    horizontal: 12,
                    vertical: 12,
                  ),
                  border: OutlineInputBorder(
                    borderRadius: BorderRadius.circular(10),
                    borderSide: BorderSide(
                      color: hasError ? AppColors.error : borderColor,
                      width: 1.0,
                    ),
                  ),
                  enabledBorder: OutlineInputBorder(
                    borderRadius: BorderRadius.circular(10),
                    borderSide: BorderSide(
                      color: hasError ? AppColors.error : borderColor,
                      width: 1.0,
                    ),
                  ),
                  focusedBorder: OutlineInputBorder(
                    borderRadius: BorderRadius.circular(10),
                    borderSide: BorderSide(
                      color: hasError ? AppColors.error : AppColors.primary,
                      width: 1.5,
                    ),
                  ),
                ),
              ),
            ),
          ],
        );
      },
    );
  }
}
