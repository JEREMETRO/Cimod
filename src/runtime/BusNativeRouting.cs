using S = PathManager.Segment;

namespace CIM2.Bus
{
    public static class BusNativeRouting
    {
        private static bool RideAllowed(TransportPathSegment segment)
        {
            return segment == null || BusDualDispatch.IsContinuationAllowed(segment.m_line,
                segment.m_stopIndex, segment.m_stopIndex + 1);
        }

        public static bool CanBoard(S segment)
        {
            TransportPathSegment transport = segment as TransportPathSegment;
            return RideAllowed(transport) && (transport == null ||
                BusDualDispatch.IsPassengerStop(transport.m_line, transport.m_stopIndex));
        }

        public static bool CanAlight(S segment)
        {
            TransportPathSegment transport = segment as TransportPathSegment;
            return RideAllowed(transport) && (transport == null ||
                BusDualDispatch.IsPassengerStop(transport.m_line, transport.m_stopIndex + 1));
        }

        public static bool CanTraverse(S from, S to)
        {
            TransportPathSegment first = from as TransportPathSegment;
            TransportPathSegment second = to as TransportPathSegment;
            if (!BusDualDispatch.NeedsBoundaryCheck(first==null?null:first.m_line,second==null?null:second.m_line))
                return true;
            if (!RideAllowed(first) || !RideAllowed(second))
                return false;
            if (first != null && second != null && first.m_line == second.m_line)
            {
                if (!BusDualDispatch.IsContinuationAllowed(first.m_line, first.m_stopIndex, second.m_stopIndex))
                    return false;
                if (first.m_stopIndex + 1 == second.m_stopIndex)
                    return true;
            }
            return (first == null || BusDualDispatch.IsPassengerStop(first.m_line, first.m_stopIndex + 1))
                && (second == null || BusDualDispatch.IsPassengerStop(second.m_line, second.m_stopIndex));
        }

        public static bool CanContinue(CitizenData citizen, TransportPathSegment current, TransportPathSegment next)
        {
            if (current == null || next == null || current.m_line != next.m_line)
                return false;
            return RideAllowed(current) && RideAllowed(next) &&
                BusDualDispatch.IsContinuationAllowed(current.m_line, current.m_stopIndex, next.m_stopIndex);
        }
    }
}
