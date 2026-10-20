using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Clipper2Lib;
using TranSimCS.Debugging;
using TranSimCS.Geometry;
using TranSimCS.Model;
using TranSimCS.Polygons;
using TranSimCS.Roads.Range;
using TranSimCS.Setting;
using TranSimCS.SilkNet;
using TranSimCS.Spline;
using static TranSimCS.Geometry.GeometryUtils;

namespace TranSimCS.Roads.Strip {
    public static class SegmentRenderer {
        /*
         * TODO: Works poorly on single-ended road nodes.
         * Split into 2 strategies, each with their own algorithms
         */


        /// <summary>
        /// Generates the mesh for a road segment.
        /// </summary>
        /// <param name="connection">road segment</param>
        /// <param name="renderHelper">render helper</param>
        public static void GenerateRoadSegmentFullMesh(RoadStrip connection, MultiMesh renderHelper) {
            if(connection == null || connection.Lanes.Count == 0) return;

            //Clearly needs 2 strategies: one for previews and other for real roads.

            foreach (var lane in connection.Lanes) {
                renderHelper.AddAll(lane.GetMesh());
            }

            //Draw the road finish, Calculate length of the road
            var length = GenerateRoadSegmentFinish(connection, renderHelper);            

            //If this segment is single-ended, draw the inner island
            if (connection.IsSingleEnded()) 
                RenderSingleEndedInnerCircle(connection, renderHelper, length);
            
            //If the road is only 1 lane, do not render the islands
            if (connection.Lanes.Count >= 2)
                RenderRoadSegmentPolygons(connection, renderHelper, length);
        }

        public static float GenerateRoadSegmentFinish(RoadStrip connection, MultiMesh renderHelper) {
            var accuracy = Settings.RoadAccuracy;

            //Calculate road length
            var topRange = connection.Bounds;
            var (leftTop, rightTop) = LaneRangeMethods.GenerateSplines(topRange);
            var lengthL = CountLength(leftTop);
            var lengthR = CountLength(rightTop);
            var length = lengthL + lengthR;

            //Draw the road finish
            var finish = connection.Finish;
            var texture = finish.subsurface.GetTexture();
            var height = finish.depth;
            //Tan of angles at or above 90 degrees is negative or infinite (float PI/2 overshoots), which would invert the range
            var breadth = MathF.Max(0f, finish.depth * MathF.Tan(finish.angle));

            if (texture == null) return length;
            var bottomRange = new LaneRange(
                connection,
                new(topRange.startRange.Min - breadth, topRange.startRange.Max + breadth),
                new(topRange.endRange.Min - breadth, topRange.endRange.Max + breadth)
            );
            var (leftDown, rightDown) = LaneRangeMethods.GenerateSplines(bottomRange, -height);

            var splineFrame = connection.OrthodistantBasis;
            var bounds = connection.Bounds;

            var swidth = bounds.startRange.Width();
            var ewidth = bounds.endRange.Width();
            var avgWidth = (swidth + ewidth) / 2;

            var sideLen = new Vector2(height, breadth).Length();

            var zeroFn = UniformTexturing.WithFixedU(0);
            var sideLenFn = UniformTexturing.WithFixedU(sideLen);
            var avgWidthFn = UniformTexturing.WithFixedU(avgWidth);

            var leftPointsL = UniformTexturing.UniformTextured(leftDown, zeroFn);
            var leftPointsR = UniformTexturing.UniformTextured(leftTop, sideLenFn);
            var rightPointsL = UniformTexturing.UniformTextured(rightTop, zeroFn);
            var rightPointsR = UniformTexturing.UniformTextured(rightDown, sideLenFn);
            var bottomPointsL = UniformTexturing.UniformTextured(rightDown, zeroFn);
            var bottomPointsR = UniformTexturing.UniformTextured(leftDown, avgWidthFn);

            //Draw the strips
            Mesh finishBin = renderHelper.GetOrCreateRenderBinForced(texture.Value);
            finishBin.DrawStrip(leftPointsL, leftPointsR);
            finishBin.DrawStrip(rightPointsL, rightPointsR);
            finishBin.DrawStrip(bottomPointsL, bottomPointsR);

            //Draw the endcaps
            var leftUpStartPos = leftTop[0];
            var rightUpStartPos = rightTop[0];
            var rightDownStartPos = rightDown[0];
            var leftDownStartPos = leftDown[0];
            GenerateEndCap(leftUpStartPos, rightUpStartPos, rightDownStartPos, leftDownStartPos, swidth, height, breadth, finishBin);

            var leftUpEndPos = leftTop.Last();
            var rightUpEndPos = rightTop.Last();
            var rightDownEndPos = rightDown.Last();
            var leftDownEndPos = leftDown.Last();
            GenerateEndCap(rightUpEndPos, leftUpEndPos, leftDownEndPos, rightDownEndPos, swidth, height, breadth, finishBin);

            return length;
        }

        public static void RenderSingleEndedInnerCircle(RoadStrip connection, MultiMesh renderHelper, float length) {
            var accuracy = Settings.RoadAccuracy;
            //Compute the limits of the road segment
            Interval<float> leftBounds = default, rightBounds = default;
            foreach (var lane in connection.Lanes) {
                var boundsA = lane.StartLane.Bounds;
                var boundsB = lane.EndLane.Bounds;
                var centerA = boundsA.Middle();
                var centerB = boundsB.Middle();
                if (centerA > centerB) DataUtil.Swap(ref boundsA, ref boundsB);
                leftBounds = leftBounds.Union(boundsA);
                rightBounds = rightBounds.Union(boundsB);
            }

            float a = leftBounds.Max;
            float b = rightBounds.Min;
            var points = connection.GenerateSpline(b, a);

            var pointsFlat = FlattenPath(points);
            DrawIsland(Surface.Grass, Surface.Concrete, renderHelper, OrthodistantBasis.Identity, new PathD(pointsFlat), 0.1f, 1);
        }

        public static void RenderRoadSegmentPolygons(RoadStrip connection, MultiMesh renderHelper, float length) {
            var splineFrame = connection.OrthodistantBasis;

            //Find fill polygons for lane strips
            var laneRanges = new List<DualRange>();
            var fstag = connection.Bounds.ToDualRange();
            laneRanges.Add(fstag);
            laneRanges.AddRange(connection.Extents.Groups.Select(x => x.Bounds));

            List<Polygon> polygons = [];
            foreach (var lane in laneRanges) {
                //Widen the lane range
                float dwidth = 0.001f;
                var widened = lane;
                widened.startRange = new(widened.startRange.Min - dwidth, widened.startRange.Max + dwidth);
                widened.endRange = new(widened.endRange.Min - dwidth, widened.endRange.Max + dwidth);
                var pos1L = widened.startRange.Min;
                var pos1R = widened.startRange.Max;
                var pos2L = -widened.endRange.Max;
                var pos2R = -widened.endRange.Min;
                Debug.WriteLine($"Generating polygon for lane range: {pos1L}, {pos1R} -> {pos2L}, {pos2R}");
                //The polygon lives in the road's (offset, t) parameter space, where the lateral offset is the same
                //smoothstep blend of the start and end offsets that SamplePosition applies. A plain lerp would only
                //agree with the rendered lane edges on straight roads; on curved strips it drifts, so the islands
                //would poke out past the asphalt. Interpolate the width with the same function instead.
                //The islands are built against the road's centre line (the zero spline), so the offsets are measured
                //from the middle of the road rather than from one of its edges. The end range is negated because the
                //end node faces the opposite way, so the two ends sit on opposite sides of zero and interpolating
                //them directly would sweep across the whole road width instead of tracing one edge.
                var leftStart = pos1L;
                var leftEnd = pos2L;
                var rightStart = pos1R;
                var rightEnd = pos2R;
                int numberOfPoints = Settings.RoadAccuracy;
                var path = new PathD();
                for(int i = 0; i < numberOfPoints; i++) {
                    var t = (float)i / (numberOfPoints-1);
                    var p = new PointD(t.SmoothStep(rightStart, rightEnd), t * length);
                    path.Add(p);
                }
                for (int i = 0; i < numberOfPoints; i++) {
                    var t = (float)i / (numberOfPoints - 1);
                    t = 1 - t;
                    var p = new PointD(t.SmoothStep(leftStart, leftEnd), t * length);
                    path.Add(p);
                }
                var polygon = new Polygon(path, FillRule.EvenOdd);
                polygons.Add(polygon);
            }

            ValidateGeneratedPolygons(fstag, polygons);

            //Create the global polygon
            var globalPolygon = polygons[0];
            var lanePolygons = polygons.Skip(1).ToArray();

            //Perform the separation logic
            var islandsPoly = globalPolygon.SubtractMore(lanePolygons);

            ValidateGeneratedPolygons(fstag, [islandsPoly]);

            //Back-transform the paths
            //foreach (var path in islandsPoly.path)
            //DrawIsland(Surface.Grass, Surface.Concrete, renderHelper, splineFrame, path, 0.1f, length);
            //foreach (var path in lanePolygons)
            //    DrawIsland(Surface.Grass, Surface.Concrete, renderHelper, splineFrame, path.path[0], 0.1f, length);
            DrawIsland(Surface.Grass, Surface.Concrete, renderHelper, splineFrame, globalPolygon.path[0], 0.1f, length);

        }

        [Conditional("DEBUG")]
        private static void ValidateGeneratedPolygons(DualRange bounds, List<Polygon> polygons) {
            var min = float.Min(bounds.startRange.Min, -bounds.endRange.Max);
            var max = float.Max(bounds.startRange.Max, -bounds.endRange.Min);

            for (int i = 0; i < polygons.Count; i++) {
                var polygon = polygons[i];
                if (polygon.path.Count == 0) {
                    Debug.Print($"Polygon {i} has no paths.");
                    continue;
                }
                foreach (var path in polygon.path) {
                    if (path.Count < 3) {
                        Debug.Print($"Polygon {i} has a path with less than 3 points.");
                    }
                    if(path.Any(p => p.x < min || p.x > max)) {
                        Debug.Print($"Polygon {i} has a point outside the expected range [{min}, {max}].");
                    }
                }
            }
        }

        public static PathD FlattenPath(IEnumerable<Vector3> points) => new PathD(points.Select(v => new PointD(v.X, v.Z)));

        public static void DrawIsland(Surface surface, Surface sideSurface, MultiMesh mesh, OrthodistantBasis frm, PathD path, float h, float stretch) {
            var area = Clipper.Area(path);
            if (area < 0) {
                path.Reverse();
                area *= -1;
            }
            //Reject polygons with a tiny width
            var perimeter = Polygon.Perimeter(path);
            var avgWidth = area / perimeter;
            if (area < 0.0001 || avgWidth < 0.01) return;

            var untransformedPath = path.Select(p => new PointD(p.x, p.y / stretch)).ToArray();

            if (DebugOptions.DebugIslands) {
                var retransformedPointsHighUp = Retransform(frm, untransformedPath, h * 2).ToArray();
                var roadBin = mesh.GetOrCreateRenderBinForced(Materials.Road);
                for (int i = 0; i < retransformedPointsHighUp.Length; i++) {
                    var prev = retransformedPointsHighUp[i];
                    var next = retransformedPointsHighUp[(i + 1) % retransformedPointsHighUp.Length];
                    roadBin.DrawLine(prev, next, Vector3.UnitY, Colors.Red);
                }
            }

            var retransformedPointsUp = Retransform(frm, untransformedPath, h);
            if (mesh.TryGetOrCreateRenderBin(sideSurface.GetTexture(), out var sideRenderBin)) {
                var retransformedPoints = Retransform(frm, untransformedPath, 0);
                var retransformedPointsCyclic = retransformedPoints.Append(retransformedPoints.First()).ToArray();
                var retransformedPointsUpCyclic = retransformedPointsUp.Append(retransformedPointsUp.First()).ToArray();
                var texturedStrip = UniformTexturing.UniformTexturedTwin(retransformedPointsCyclic, retransformedPointsUpCyclic, UniformTexturing.GenerateLaneStripVertexGen(Colors.White));
                sideRenderBin.DrawStrip(texturedStrip.Item2, texturedStrip.Item1);
            }
            if(mesh.TryGetOrCreateRenderBin(surface.GetTexture(), out var topRenderBin)) {
                //Triangulate first in 2D
                var triangulation = Triangulate2D.LongitudinalTriangulate(path.ToArray());
                var requiredTriCount = (path.Count - 2) * 3;
                Debug.Print($"Requested idx count: {requiredTriCount} triangulation: {triangulation.Length}");

                //Fill the top
                var vertices = retransformedPointsUp.Select(CreateVertex).ToArray();
                RenderUtil.InvertNormals(triangulation);
                ((Mesh)topRenderBin).DrawModel(vertices, triangulation);
            }
        }

        public static IEnumerable<Vector3> Retransform(OrthodistantBasis frame, IEnumerable<PointD> pts, float z = 0) {
            return pts.Select(pt => RetransformOne(frame, pt, z));
        }
        public static Vector3 RetransformOne(OrthodistantBasis frame, PointD vector, float z = 0){
            Debug.Print($"Retransforming point {vector.x}, {vector.y} with z={z}");
            var offsetVector = new Vector3((float)vector.x, z, 0);
            //The island polygons are built against the road's centre line (the zero spline), so their x is an offset
            //from the middle of the road. SamplePosition adds the frame's StartEndPosition to the offset, which would
            //shift the islands to the road's edge; use the centre-line frame so the offset is applied as-is.
            var centerFrame = new OrthodistantBasis(frame.ReferenceSpline, frame.NormalSpline);
            return centerFrame.SamplePosition((float)vector.y, offsetVector, offsetVector);
        }

        public static void GenerateEndCap(Vector3 ul, Vector3 ur, Vector3 dr, Vector3 dl, float width, float height, float expand, Mesh mesh) {
            var p1 = new Vertex(ul, Colors.White, new(0, 0));
            var p2 = new Vertex(ur, Colors.White, new(width, 0));
            var p3 = new Vertex(dr, Colors.White, new(width + expand, -height));
            var p4 = new Vertex(dl, Colors.White, new(-expand, -height));
            mesh.DrawQuad(p1, p2, p3, p4);
        }
    }
}