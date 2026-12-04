import 'package:mobile/core/services/api_client.dart';
import 'package:mobile/features/profile/data/models/payment_intent_models.dart';
import 'package:mobile/features/profile/data/models/payment_model.dart';
import 'package:mobile/features/profile/data/services/payment_api_service.dart';

class PaymentRepository {
  final PaymentApiService _apiService;

  PaymentRepository({PaymentApiService? apiService})
    : _apiService = apiService ?? PaymentApiService();

  Future<Result<PaymentUserDataModel>> getUserData() {
    return _apiService.getUserData();
  }

  Future<Result<PaymentResponseModel>> createPaymentIntent(
    PaymentRequestModel request,
  ) {
    return _apiService.createPaymentIntent(request);
  }

  Future<Result<PaymentResponseModel>> createCheckoutSession({
    required List<int> courseIds,
    String currency = 'usd',
    String? returnUrl,
    String? cancelUrl,
    String? couponCode,
  }) {
    return _apiService.createCheckoutSession(
      courseIds: courseIds,
      currency: currency,
      returnUrl: returnUrl,
      cancelUrl: cancelUrl,
      couponCode: couponCode,
    );
  }

  Future<Result<PaymentResponseModel>> getCheckoutStatus(String ref) {
    return _apiService.getCheckoutStatus(ref);
  }

  Future<Result<PaymentResponseModel>> confirmPayment(String paymentIntentId) {
    return _apiService.confirmPayment(paymentIntentId);
  }

  Future<Result<List<PaymentModel>>> getUserPayments() {
    return _apiService.getUserPayments();
  }

  Future<Result<RefundResultModel>> requestRefund({
    required int paymentId,
    required String reason,
  }) {
    return _apiService.requestRefund(paymentId: paymentId, reason: reason);
  }
}
