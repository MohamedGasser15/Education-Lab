using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EduLab_Contracts.DTOs.Rating
{
    public class CanRateResponseDto
    {
        public bool EligibleToRate { get; set; }
        public bool HasRated { get; set; }
        private bool? _canRate;
        public bool CanRate
        {
            get => _canRate ?? (EligibleToRate && !HasRated);
            set => _canRate = value;
        }
    }
}
