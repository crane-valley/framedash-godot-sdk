namespace Framedash
{
    // Sampling the frame that crosses the interval picks frames with probability proportional
    // to their length and reports any >= interval gap as a frame. A crossing frame therefore
    // only arms the sample; the first later frame that does not itself cross is measured.
    // The UE5 SDK implements the same rule.
    internal struct HeartbeatSampler
    {
        private float _accumulated;
        private bool _armed;

        public bool Advance(float frameDelta, float interval)
        {
            _accumulated += frameDelta;
            if (_accumulated >= interval)
            {
                _accumulated = 0f;
                _armed = true;
                return false;
            }
            if (!_armed) return false;
            _armed = false;
            return true;
        }
    }
}
