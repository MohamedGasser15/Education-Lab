using EduLab_Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using EduLab_Application.Common.Constants;
using EduLab_Domain;

namespace EduLab_Infrastructure.DB
{
    /// <summary>
    /// Seeds the database with initial data (roles, operation keys, users, categories and
    /// sample courses) when the application starts.
    /// </summary>
    public static class DbInitializer
    {
        /// <summary>
        /// Applies pending migrations and seeds the database with default data if empty.
        /// </summary>
        /// <param name="db">The application database context.</param>
        /// <param name="userManager">The user manager used to create seed users.</param>
        /// <param name="roleManager">The role manager used to create seed roles.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        public static async Task InitializeAsync(ApplicationDbContext db,
                                              UserManager<ApplicationUser> userManager,
                                              RoleManager<ApplicationRole> roleManager,
                                              bool applyMigrations = true,
                                              bool seedDemoData = true)
        {
            if (applyMigrations)
            {
                if (db.Database.IsRelational())
                {
                    if (db.Database.GetPendingMigrations().Any())
                    {
                        await db.Database.MigrateAsync();
                    }
                }
                else
                {
                    await db.Database.EnsureCreatedAsync();
                }
            }

            await SeedRolesAsync(roleManager);

            await SeedOperationKeysAsync(db);

            if (!seedDemoData)
            {
                return;
            }

            var (adminUser, instructorUser, studentUser) = await SeedUsersAsync(userManager);

            var categories = SeedCategories(db);

            var courses = SeedCourses(db, categories, instructorUser);

            SeedSectionsAndLectures(db, courses);

            SeedEnrollmentsAndCertificates(db, courses, studentUser);

            SeedPayments(db, courses, studentUser);

            SeedReviews(db, courses, studentUser);

            SeedInstructorApplications(db, studentUser);
        }

        private static async Task SeedRolesAsync(RoleManager<ApplicationRole> roleManager)
        {
            string[] roles = { SD.Admin, SD.Instructor, SD.Student , SD.InstructorPending};

            foreach (var role in roles)
            {
                if (!await roleManager.RoleExistsAsync(role))
                {
                    await roleManager.CreateAsync(new ApplicationRole { Name = role });
                }
            }
        }

        private static async Task SeedOperationKeysAsync(ApplicationDbContext db)
        {
            if (await db.OperationKeys.AnyAsync()) return;

            var operationKeys = new[]
            {
                new OperationKey { Id = (int)OperationType.Delete, Key = "حذف" },
                new OperationKey { Id = (int)OperationType.Create, Key = "إنشاء" },
                new OperationKey { Id = (int)OperationType.View, Key = "عرض" },
                new OperationKey { Id = (int)OperationType.Edit, Key = "تعديل" },
                new OperationKey { Id = (int)OperationType.Print, Key = "طباعة" },
                new OperationKey { Id = (int)OperationType.Publish, Key = "نشر" },
                new OperationKey { Id = (int)OperationType.Lock, Key = "قفل" },
                new OperationKey { Id = (int)OperationType.Unlock, Key = "فك قفل" },
                new OperationKey { Id = (int)OperationType.Approve, Key = "موافقة" },
                new OperationKey { Id = (int)OperationType.Reject, Key = "رفض" },
                new OperationKey { Id = (int)OperationType.Login, Key = "تسجيل دخول" },
            };

            await db.OperationKeys.AddRangeAsync(operationKeys);
            await db.SaveChangesAsync();
        }

        private static async Task<(ApplicationUser, ApplicationUser, ApplicationUser)> SeedUsersAsync(UserManager<ApplicationUser> userManager)
        {
            var adminUser = new ApplicationUser
            {
                UserName = "madagasser15@gmail.com",
                Email = "madagasser15@gmail.com",
                FullName = "أحمد محمد",
                Title = "مدير المنصة",
                Location = "القاهرة، مصر",
                About = "مسؤول عن إدارة المنصة ومراقبة المحتوى",
                ProfileImageUrl = null,
                GitHubUrl = "https://github.com/admin",
                LinkedInUrl = "https://linkedin.com/in/admin",
                TwitterUrl = "https://twitter.com/admin",
                FacebookUrl = "https://facebook.com/admin",
                CreatedAt = DateTime.Now
            };

            if (await userManager.FindByEmailAsync(adminUser.Email) == null)
            {
                await userManager.CreateAsync(adminUser, "Admin@123");
                await userManager.AddToRoleAsync(adminUser, "Admin");
            }

            var adminUserFromDb = await userManager.FindByEmailAsync(adminUser.Email);
            if (adminUserFromDb != null)
            {
                var existingClaims = await userManager.GetClaimsAsync(adminUserFromDb);
                var allClaims = new[]
                {
                    // Dashboard
                    "ViewDashboard",
                    // Users
                    "ViewUsers", "EditUser", "BlockUser", "DeleteUser", "CreateUser",
                    // Roles
                    "ViewRoles", "CreateRole", "EditRole", "DeleteRole", "ManageRoleClaims",
                    // Courses
                    "ViewCourses", "CreateCourse", "EditCourse", "DeleteCourse", "ApproveCourses",
                    // Categories
                    "ViewCategories", "CreateCategory", "EditCategory", "DeleteCategory",
                    // Instructor Applications
                    "ViewInstructorApplications", "HandleInstructorApplications", "DownloadInstructorCV",
                    // Refunds
                    "ViewRefunds", "ManageRefunds",
                    // Notifications
                    "ViewNotifications", "SendNotifications", "DeleteNotification",
                    // Students
                    "ViewStudents", "EditStudent", "DeleteStudent",
                    // Site Settings
                    "ViewSiteSettings", "EditSiteSettings",
                    // System
                        "ViewSystemHistory", "ViewReports",
                        "HandleReports"
                };
                foreach (var claim in allClaims)
                {
                    if (!existingClaims.Any(c => c.Type == claim))
                        await userManager.AddClaimAsync(adminUserFromDb, new Claim(claim, "true"));
                }

                // Support claims are NOT auto-granted — they must be assigned explicitly
                // via the Manage Permissions page (role claims). Remove any leftover grants
                // so the admin only sees the support inbox when a role grants it.
                var supportClaimsToRemove = existingClaims
                    .Where(c => c.Type == "ViewSupport" || c.Type == "HandleSupport")
                    .ToList();
                foreach (var claim in supportClaimsToRemove)
                {
                    await userManager.RemoveClaimAsync(adminUserFromDb, claim);
                }
            }

            var instructorUser = new ApplicationUser
            {
                Id = SD.EduLabInstructorId,
                UserName = "madagasser14@gmail.com",
                Email = "madagasser14@gmail.com",
                FullName = "EduLab",
                Title = "مدرب برمجة",
                Location = "الإسكندرية، مصر",
                About = "أعمل في تطوير البرمجيات ولدي خبرة 5 سنوات",
                ProfileImageUrl = null,
                GitHubUrl = "https://github.com/instructor",
                LinkedInUrl = "https://linkedin.com/in/instructor",
                TwitterUrl = "https://twitter.com/instructor",
                FacebookUrl = "https://facebook.com/instructor",
                CreatedAt = DateTime.Now
            };

            if (await userManager.FindByEmailAsync(instructorUser.Email) == null)
            {
                await userManager.CreateAsync(instructorUser, "Admin@123");
                await userManager.AddToRoleAsync(instructorUser, "Instructor");
            }

            var studentUser = new ApplicationUser
            {
                UserName = "madagasser13@gmail.com",
                Email = "madagasser13@gmail.com",
                FullName = "علي حسن",
                Title = "طالب",
                Location = "القاهرة، مصر",
                About = "أحب تعلم البرمجة وتطوير الويب",
                ProfileImageUrl = null,
                GitHubUrl = "https://github.com/student",
                LinkedInUrl = "https://linkedin.com/in/student",
                TwitterUrl = "https://twitter.com/student",
                FacebookUrl = "https://facebook.com/student",
                CreatedAt = DateTime.Now
            };

            if (await userManager.FindByEmailAsync(studentUser.Email) == null)
            {
                await userManager.CreateAsync(studentUser, "Admin@123");
                await userManager.AddToRoleAsync(studentUser, "Student");
            }

            var dbAdmin = await userManager.FindByEmailAsync(adminUser.Email);
            var dbInstructor = await userManager.FindByEmailAsync(instructorUser.Email);
            var dbStudent = await userManager.FindByEmailAsync(studentUser.Email);

            return (dbAdmin!, dbInstructor!, dbStudent!);
        }

        private static List<Category> SeedCategories(ApplicationDbContext db)
        {
            var existing = db.Categories.ToList();

            var categories = new List<Category>
            {
                new Category { Category_Name = "برمجة", Category_EnglishName = "Programming" },
                new Category { Category_Name = "تطوير الويب", Category_EnglishName = "Web Development" },
                new Category { Category_Name = "تطوير تطبيقات الموبايل", Category_EnglishName = "Mobile Development" },
                new Category { Category_Name = "تطوير الألعاب", Category_EnglishName = "Game Development" },
                new Category { Category_Name = "هندسة البرمجيات", Category_EnglishName = "Software Engineering" },
                new Category { Category_Name = "DevOps", Category_EnglishName = "DevOps" },
                new Category { Category_Name = "علوم البيانات", Category_EnglishName = "Data Science" },
                new Category { Category_Name = "تحليل البيانات", Category_EnglishName = "Data Analysis" },
                new Category { Category_Name = "التعلم الآلي", Category_EnglishName = "Machine Learning" },
                new Category { Category_Name = "الذكاء الاصطناعي", Category_EnglishName = "Artificial Intelligence" },
                new Category { Category_Name = "قواعد البيانات", Category_EnglishName = "Databases" },
                new Category { Category_Name = "تقنية المعلومات", Category_EnglishName = "IT & Software" },
                new Category { Category_Name = "أمن المعلومات", Category_EnglishName = "Cyber Security" },
                new Category { Category_Name = "الشبكات", Category_EnglishName = "Networking" },
                new Category { Category_Name = "الحوسبة السحابية", Category_EnglishName = "Cloud Computing" },
                new Category { Category_Name = "أعمال", Category_EnglishName = "Business" },
                new Category { Category_Name = "ريادة الأعمال", Category_EnglishName = "Entrepreneurship" },
                new Category { Category_Name = "إدارة المشاريع", Category_EnglishName = "Project Management" },
                new Category { Category_Name = "المبيعات", Category_EnglishName = "Sales" },
                new Category { Category_Name = "التسويق", Category_EnglishName = "Marketing" },
                new Category { Category_Name = "التسويق الرقمي", Category_EnglishName = "Digital Marketing" },
                new Category { Category_Name = "المالية والمحاسبة", Category_EnglishName = "Finance & Accounting" },
                new Category { Category_Name = "الاستثمار", Category_EnglishName = "Investing" },
                new Category { Category_Name = "إنتاجية المكتب", Category_EnglishName = "Office Productivity" },
                new Category { Category_Name = "التنمية الشخصية", Category_EnglishName = "Personal Development" },
                new Category { Category_Name = "القيادة", Category_EnglishName = "Leadership" },
                new Category { Category_Name = "التواصل", Category_EnglishName = "Communication" },
                new Category { Category_Name = "التفاوض", Category_EnglishName = "Negotiation" },
                new Category { Category_Name = "تصميم", Category_EnglishName = "Design" },
                new Category { Category_Name = "تصميم الجرافيك", Category_EnglishName = "Graphic Design" },
                new Category { Category_Name = "تصميم واجهات المستخدم", Category_EnglishName = "UI/UX Design" },
                new Category { Category_Name = "نشر التصميمات", Category_EnglishName = "Design Tools" },
                new Category { Category_Name = "نمط الحياة", Category_EnglishName = "Lifestyle" },
                new Category { Category_Name = "الموضة", Category_EnglishName = "Fashion" },
                new Category { Category_Name = "الطبخ", Category_EnglishName = "Cooking" },
                new Category { Category_Name = "الصحة واللياقة", Category_EnglishName = "Health & Fitness" },
                new Category { Category_Name = "التغذية", Category_EnglishName = "Nutrition" },
                new Category { Category_Name = "الرياضة", Category_EnglishName = "Sports" },
                new Category { Category_Name = "التصوير والفيديو", Category_EnglishName = "Photography & Video" },
                new Category { Category_Name = "الموسيقى", Category_EnglishName = "Music" },
                new Category { Category_Name = "التعليم والأكاديميات", Category_EnglishName = "Teaching & Academics" },
                new Category { Category_Name = "الهندسة", Category_EnglishName = "Engineering" },
                new Category { Category_Name = "الرياضيات", Category_EnglishName = "Math" },
                new Category { Category_Name = "الفيزياء", Category_EnglishName = "Physics" },
                new Category { Category_Name = "الكيمياء", Category_EnglishName = "Chemistry" },
                new Category { Category_Name = "الطب", Category_EnglishName = "Medicine" },
                new Category { Category_Name = "القانون", Category_EnglishName = "Law" },
                new Category { Category_Name = "علم النفس", Category_EnglishName = "Psychology" },
                new Category { Category_Name = "التاريخ", Category_EnglishName = "History" },
                new Category { Category_Name = "الجغرافيا", Category_EnglishName = "Geography" },
                new Category { Category_Name = "لغات", Category_EnglishName = "Languages" },
                new Category { Category_Name = "اللغة الإنجليزية", Category_EnglishName = "English Language" },
                new Category { Category_Name = "اللغة العربية", Category_EnglishName = "Arabic Language" },
                new Category { Category_Name = "كتابة المحتوى", Category_EnglishName = "Content Writing" },
                new Category { Category_Name = "التدريب المهني", Category_EnglishName = "Professional Training" }
            };

            foreach (var category in categories)
            {
                if (!existing.Any(c => c.Category_EnglishName == category.Category_EnglishName))
                {
                    category.CreatedAt = DateTime.Now;
                    db.Categories.Add(category);
                }
            }

            db.SaveChanges();

            return db.Categories.ToList();
        }

        private static List<Course> SeedCourses(ApplicationDbContext db, List<Category> categories, ApplicationUser instructor)
        {
            if (db.Courses.Any()) return db.Courses.ToList();

            var courses = new List<Course>
            {
                new Course
                {
                    Title = "تعلم C# من الصفر للإحتراف",
                    Description = "دورة شاملة لتعلم لغة C# من الأساسيات وحتى المستوى المتقدم",
                    ShortDescription = "تعلم C# بسهولة",
                    Price = 199.99m,
                    Discount = 149.99m,
                    ThumbnailUrl = "/Images/Courses/Default.png",
                    CreatedAt = DateTime.Now,
                    InstructorId = instructor.Id,
                    CategoryId = categories.First(c => c.Category_Name == "برمجة").Category_Id,
                    Level = "مبتدئ",
                    Language = "العربية",
                    Duration = 30,
                    HasCertificate = true,
                    Requirements = new List<string> { "جهاز كمبيوتر", "برنامج Visual Studio" },
                    Learnings = new List<string> { "أساسيات البرمجة", "كتابة كود نظيف", "بناء تطبيقات حقيقية" },
                    TargetAudience = "المبتدئين في البرمجة",
                    Status = Coursestatus.Approved

                },
                new Course
                {
                    Title = "تعلم تطوير الويب باستخدام ASP.NET Core",
                    Description = "دورة متكاملة لتعلم بناء تطبيقات الويب باستخدام ASP.NET Core",
                    ShortDescription = "تطوير الويب باستخدام ASP.NET Core",
                    Price = 299.99m,
                    ThumbnailUrl = "/Images/Courses/Default.png",
                    CreatedAt = DateTime.Now,
                    InstructorId = instructor.Id,
                    CategoryId = categories.First(c => c.Category_Name == "برمجة").Category_Id,
                    Level = "متوسط",
                    Language = "العربية",
                    Duration = 45,
                    HasCertificate = true,
                    Requirements = new List<string> { "معرفة أساسية بـ C#", "Visual Studio" },
                    Learnings = new List<string> { "بناء APIs", "MVC Architecture", "Entity Framework Core" },
                    TargetAudience = "المبرمجين الراغبين في تعلم تطوير الويب",
                    Status = Coursestatus.Approved
                }
            };

            db.Courses.AddRange(courses);
            db.SaveChanges();

            return courses;
        }

        private static void SeedSectionsAndLectures(ApplicationDbContext db, List<Course> courses)
        {
            if (db.Sections.Any()) return;

            var sections = new List<Section>();
            var lectures = new List<Lecture>();

            foreach (var course in courses)
            {
                if (course.Title.Contains("C#"))
                {
                    var section1 = new Section
                    {
                        Title = "مقدمة إلى C#",
                        Order = 1,
                        CourseId = course.Id
                    };
                    sections.Add(section1);

                    lectures.AddRange(new List<Lecture>
                    {
                        new Lecture
                        {
                            Title = "ما هي لغة C#؟",
                            ArticleContent = "C# هي لغة برمجة كائنية التوجه...",
                            ContentType = ContentType.Article,
                            Duration = 15,
                            Order = 1,
                            IsFreePreview = true,
                            Section = section1
                        },
                        new Lecture
                        {
                            Title = "تثبيت الأدوات المطلوبة",
                            VideoUrl = "https://example.com/video1",
                            ContentType = ContentType.Video,
                            Duration = 20,
                            Order = 2,
                            IsFreePreview = true,
                            Section = section1
                        }
                    });

                    var section2 = new Section
                    {
                        Title = "أساسيات البرمجة",
                        Order = 2,
                        CourseId = course.Id
                    };
                    sections.Add(section2);

                    lectures.AddRange(new List<Lecture>
                    {
                        new Lecture
                        {
                            Title = "المتغيرات وأنواع البيانات",
                            VideoUrl = "https://example.com/video2",
                            ContentType = ContentType.Video,
                            Duration = 25,
                            Order = 1,
                            IsFreePreview = false,
                            Section = section2
                        }
                    });
                }
                else if (course.Title.Contains("ASP.NET Core"))
                {
                    var section1 = new Section
                    {
                        Title = "مقدمة إلى ASP.NET Core",
                        Order = 1,
                        CourseId = course.Id
                    };
                    sections.Add(section1);

                    lectures.Add(new Lecture
                    {
                        Title = "ما هو ASP.NET Core؟",
                        ArticleContent = "ASP.NET Core هو إطار عمل مفتوح المصدر...",
                        ContentType = ContentType.Article,
                        Duration = 15,
                        Order = 1,
                        IsFreePreview = true,
                        Section = section1
                    });
                }
            }

            db.Sections.AddRange(sections);
            db.Lectures.AddRange(lectures);
            db.SaveChanges();
        }

        private static void SeedEnrollmentsAndCertificates(ApplicationDbContext db, List<Course> courses, ApplicationUser student)
        {
            if (db.Enrollments.Any() || courses.Count < 2) return;

            var enrollments = new List<Enrollment>
            {
                new Enrollment
                {
                    CourseId = courses[0].Id,
                    UserId = student.Id,
                    EnrolledAt = DateTime.Now.AddDays(-10)
                },
                new Enrollment
                {
                    CourseId = courses[1].Id,
                    UserId = student.Id,
                    EnrolledAt = DateTime.Now.AddDays(-5)
                }
            };

            db.Enrollments.AddRange(enrollments);
            db.SaveChanges();

            // Add certificates for completed courses
            if (!db.Certificates.Any())
            {
                var certificates = new List<Certificate>
            {
                new Certificate
                {
                    Name = "Certificate of Completion - Course 1",
                    Issuer = "EduLab",
                    Year = DateTime.Now.Year,
                    UserId = student.Id
                },
                new Certificate
                {
                    Name = "Certificate of Completion - Course 2",
                    Issuer = "EduLab",
                    Year = DateTime.Now.Year,
                    UserId = student.Id
                }
            };
                db.Certificates.AddRange(certificates);
                db.SaveChanges();
            }

            // Add course progress
            if (!db.CourseProgresses.Any())
            {
                var lectures = db.Lectures.ToList();
                var progresses = new List<CourseProgress>
                {
                    new CourseProgress
                    {
                        EnrollmentId = enrollments[0].Id,
                        LectureId = lectures[0].Id,
                        IsCompleted = true
                    },
                    new CourseProgress
                    {
                        EnrollmentId = enrollments[0].Id,
                        LectureId = lectures[1].Id,
                        IsCompleted = true
                    }
                };

                db.CourseProgresses.AddRange(progresses);
                db.SaveChanges();
            }
        }

        private static void SeedPayments(ApplicationDbContext db, List<Course> courses, ApplicationUser student)
        {
            if (db.Payments.Any() || courses.Count < 2) return;

            var payments = new List<Payment>
            {
                new Payment
                {
                    UserId = student.Id,
                    CourseId = courses[0].Id,
                    Amount = courses[0].Discount ?? courses[0].Price,
                    PaymentMethod = "بطاقة ائتمانية",
                    Status = "مكتمل",
                    PaidAt = DateTime.Now.AddDays(-11),
                    StripeSessionId = "seed_session_1"
                },
                new Payment
                {
                    UserId = student.Id,
                    CourseId = courses[1].Id,
                    Amount = courses[1].Price,
                    PaymentMethod = "PayPal",
                    Status = "مكتمل",
                    PaidAt = DateTime.Now.AddDays(-6),
                    StripeSessionId = "seed_session_2"
                }
            };

            db.Payments.AddRange(payments);
            db.SaveChanges();
        }

        private static void SeedReviews(ApplicationDbContext db, List<Course> courses, ApplicationUser student)
        {
            if (db.Reviews.Any()) return;

            var reviews = new List<Review>
            {
                new Review
                {
                    CourseId = courses[0].Id,
                    UserId = student.Id,
                    Rating = 5,
                    Comment = "دورة رائعة، شرح واضح ومفيد",
                    CreatedAt = DateTime.Now.AddDays(-3)
                },
                new Review
                {
                    CourseId = courses[1].Id,
                    UserId = student.Id,
                    Rating = 4,
                    Comment = "محتوى جيد ولكن يحتاج المزيد من الأمثلة",
                    CreatedAt = DateTime.Now.AddDays(-1)
                }
            };

            db.Reviews.AddRange(reviews);
            db.SaveChanges();
        }

        private static void SeedInstructorApplications(ApplicationDbContext db, ApplicationUser student)
        {
            if (db.InstructorApplications.Any()) return;

            var application = new InstructorApplication
            {
                UserId = student.Id,
                Specialization = "برمجة و تطوير الويب",
                Experience = "3 سنوات خبرة كمطور ويب في شركات مختلفة",
                Skills = "C#, ASP.NET Core, SQL, JavaScript, React", 
                CvUrl = "/uploads/cv/student-cv.pdf",
                Status = SD.ApplicationStatusPending,
                AppliedDate = DateTime.UtcNow.AddDays(-15),
            };

            db.InstructorApplications.Add(application);
            db.SaveChanges();
        }
    }
}