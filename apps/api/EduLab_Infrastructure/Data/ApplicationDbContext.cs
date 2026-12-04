using EduLab_Domain;
using EduLab_Domain.Entities;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EduLab_Infrastructure.DB
{
    /// <summary>
    /// The Entity Framework Core database context for the EduLab application.
    /// Configures entity relationships and delete behaviors in <see cref="OnModelCreating"/>.
    /// </summary>
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser , ApplicationRole, string>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ApplicationDbContext"/> class.
        /// </summary>
        /// <param name="options">The database context options.</param>
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
        {
        }
        public DbSet<ApplicationUser> ApplicationUsers { get; set; }
        public DbSet<Course> Courses { get; set; }
        public DbSet<Category> Categories { get; set; }
        public DbSet<Section> Sections { get; set; }
        public DbSet<Lecture> Lectures { get; set; }
        public DbSet<LectureResource> LectureResources { get; set; }
        public DbSet<Cart> Carts { get; set; }
        public DbSet<CartItem> CartItems { get; set; }
        public DbSet<Enrollment> Enrollments { get; set; }
        public DbSet<History> Histories { get; set; }
        public DbSet<UserSession> UserSessions { get; set; }
        public DbSet<Review> Reviews { get; set; }
        public DbSet<Rating> Ratings { get; set; }
        public DbSet<Wishlist> WishlistItems { get; set; }
        public DbSet<Notification> Notifications { get; set; }
        public DbSet<Payment> Payments { get; set; }
        public DbSet<RefreshToken> RefreshTokens { get; set; }
        public DbSet<InstructorApplication> InstructorApplications { get; set; }
        public DbSet<CourseProgress> CourseProgresses { get; set; }
        public DbSet<Certificate> Certificates { get; set; }
        public DbSet<SiteSettings> SiteSettings { get; set; }
        public DbSet<LectureComment> LectureComments { get; set; }
        public DbSet<OperationKey> OperationKeys { get; set; }
        public DbSet<RefundRequest> RefundRequests { get; set; }
        public DbSet<CourseCertificate> CourseCertificates { get; set; }
        public DbSet<Report> Reports { get; set; }
        public DbSet<SupportConversation> SupportConversations { get; set; }
        public DbSet<SupportMessage> SupportMessages { get; set; }
        public DbSet<Coupon> Coupons { get; set; }
        public DbSet<CouponUsage> CouponUsages { get; set; }
        public DbSet<CheckoutTransaction> CheckoutTransactions { get; set; }
        public DbSet<ProcessedStripeEvent> ProcessedStripeEvents { get; set; }
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Enrollment>()
                .HasOne(e => e.User)
                .WithMany(u => u.Enrollments)
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<CourseProgress>()
                .HasOne(cp => cp.Enrollment)
                .WithMany()
                .HasForeignKey(cp => cp.EnrollmentId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<CourseCertificate>()
                .HasOne(cc => cc.Enrollment)
                .WithMany()
                .HasForeignKey(cc => cc.EnrollmentId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<CourseCertificate>()
                .HasIndex(cc => cc.EnrollmentId)
                .IsUnique();

            modelBuilder.Entity<CourseCertificate>()
                .HasIndex(cc => cc.CertificateCode)
                .IsUnique();

            modelBuilder.Entity<Course>()
                .HasOne(c => c.Instructor)
                .WithMany(u => u.CoursesCreated)
                .HasForeignKey(c => c.InstructorId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Course>()
                .HasOne(c => c.Category)
                .WithMany(c => c.Courses)
                .HasForeignKey(c => c.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Payment>()
                .HasOne(p => p.User)
                .WithMany()
                .HasForeignKey(p => p.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Payment>()
                .HasOne(p => p.Course)
                .WithMany(c => c.Payments)
                .HasForeignKey(p => p.CourseId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Payment>(entity =>
            {
                entity.Property(p => p.Amount).HasPrecision(18, 2);
                entity.Property(p => p.DiscountAmount).HasPrecision(18, 2);
                entity.Property(p => p.RefundedAmount).HasPrecision(18, 2);
                entity.HasIndex(p => new { p.PaymentIntentId, p.CourseId })
                    .IsUnique()
                    .HasFilter("[PaymentIntentId] IS NOT NULL");
                entity.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_Payments_Amount_NonNegative", "[Amount] >= 0");
                    t.HasCheckConstraint("CK_Payments_RefundedAmount_NonNegative", "[RefundedAmount] >= 0");
                    t.HasCheckConstraint("CK_Payments_RefundedAmount_Lte_Amount", "[RefundedAmount] <= [Amount]");
                });
            });

            modelBuilder.Entity<Course>(entity =>
            {
                entity.Property(c => c.Price).HasPrecision(18, 2);
                entity.Property(c => c.Discount).HasPrecision(18, 2);
            });

            modelBuilder.Entity<RefundRequest>()
                .HasOne(r => r.Payment)
                .WithMany()
                .HasForeignKey(r => r.PaymentId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<RefundRequest>()
                .HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<RefundRequest>()
                .HasIndex(r => r.PaymentId)
                .IsUnique()
                .HasFilter("[Status] IN ('pending', 'processing')");


            modelBuilder.Entity<Review>()
                .HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Rating>()
                .HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Rating>()
                .HasOne(r => r.Course)
                .WithMany(c => c.Ratings)
                .HasForeignKey(r => r.CourseId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Review>()
                .HasOne(r => r.Course)
                .WithMany()
                .HasForeignKey(r => r.CourseId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Section>()
                .HasOne(s => s.Course)
                .WithMany(c => c.Sections)
                .HasForeignKey(s => s.CourseId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Lecture>()
                .HasOne(l => l.Section)
                .WithMany(s => s.Lectures)
                .HasForeignKey(l => l.SectionId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<InstructorApplication>()
                .HasOne(ia => ia.User)
                .WithMany()
                .HasForeignKey(ia => ia.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<History>()
                .HasOne(h => h.User)
                .WithMany()
                .HasForeignKey(h => h.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<History>()
                .HasOne(h => h.OperationKey)
                .WithMany()
                .HasForeignKey(h => h.OperationKeyId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<Cart>()
                .HasOne(c => c.User)
                .WithMany()
                .HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Wishlist>()
                .HasOne(w => w.User)
                .WithMany()
                .HasForeignKey(w => w.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Notification>()
                .HasOne(n => n.User)
                .WithMany()
                .HasForeignKey(n => n.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Report>()
                .HasOne(r => r.Reporter)
                .WithMany()
                .HasForeignKey(r => r.ReporterId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Report>()
                .HasIndex(r => new { r.ReporterId, r.Type, r.TargetId })
                .IsUnique();

            // Performance Composite & Integrity Indexes
            modelBuilder.Entity<Enrollment>()
                .HasIndex(e => new { e.UserId, e.CourseId })
                .IsUnique();

            modelBuilder.Entity<Wishlist>()
                .HasIndex(w => new { w.UserId, w.CourseId });

            modelBuilder.Entity<Course>()
                .HasIndex(c => new { c.Status, c.CategoryId });

            modelBuilder.Entity<Course>()
                .HasIndex(c => new { c.Status, c.CreatedAt });

            modelBuilder.Entity<Course>()
                .HasIndex(c => new { c.InstructorId, c.CreatedAt });

            modelBuilder.Entity<Payment>()
                .HasIndex(p => new { p.UserId, p.PaidAt });

            modelBuilder.Entity<RefundRequest>()
                .HasIndex(r => new { r.Status, r.CreatedAt });

            modelBuilder.Entity<Rating>()
                .HasIndex(r => new { r.CourseId, r.UserId });

            modelBuilder.Entity<CourseProgress>()
                .HasIndex(cp => new { cp.EnrollmentId, cp.LectureId });

            // Coupon Configurations
            modelBuilder.Entity<Coupon>(entity =>
            {
                entity.HasIndex(c => c.Code).IsUnique();
                entity.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_Coupons_DiscountValue_NonNegative", "[DiscountValue] >= 0");
                    t.HasCheckConstraint("CK_Coupons_TimesUsed_NonNegative", "[TimesUsed] >= 0");
                    t.HasCheckConstraint("CK_Coupons_Percentage_Range", "[DiscountType] <> 1 OR ([DiscountValue] > 0 AND [DiscountValue] <= 100)");
                });
            });

            modelBuilder.Entity<CouponUsage>()
                .HasIndex(cu => new { cu.CouponId, cu.PaymentIntentId })
                .IsUnique()
                .HasFilter("[PaymentIntentId] IS NOT NULL");

            modelBuilder.Entity<CheckoutTransaction>(entity =>
            {
                entity.HasIndex(ct => ct.ReferenceId).IsUnique();
                entity.HasIndex(ct => ct.StripePaymentIntentId)
                    .IsUnique()
                    .HasFilter("[StripePaymentIntentId] IS NOT NULL");
                entity.HasIndex(ct => ct.StripeSessionId)
                    .IsUnique()
                    .HasFilter("[StripeSessionId] IS NOT NULL");
                entity.HasOne(ct => ct.User)
                    .WithMany()
                    .HasForeignKey(ct => ct.UserId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(ct => ct.Coupon)
                    .WithMany()
                    .HasForeignKey(ct => ct.CouponId)
                    .OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<ProcessedStripeEvent>()
                .HasIndex(e => e.EventId)
                .IsUnique();

            modelBuilder.Entity<Cart>()
                .HasOne(c => c.AppliedCoupon)
                .WithMany(cp => cp.Carts)
                .HasForeignKey(c => c.AppliedCouponId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<CouponUsage>()
                .HasOne(cu => cu.Coupon)
                .WithMany(c => c.Usages)
                .HasForeignKey(cu => cu.CouponId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<CouponUsage>()
                .HasOne(cu => cu.User)
                .WithMany()
                .HasForeignKey(cu => cu.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}
